//! Every file and folder name, in memory only.
use crate::win::*;
use std::collections::HashMap;
use std::hash::{BuildHasherDefault, Hasher};
use std::sync::{Condvar, Mutex};

pub const NONE: u32 = u32::MAX;
const F_DIR: u8 = 1;
const F_LOW: u8 = 2; // belongs to Windows or a program: shown after everything else
const F_DEAD: u8 = 4;

#[derive(Default)]
pub struct Same(u64);
impl Hasher for Same { fn finish(&self) -> u64 { self.0 } fn write(&mut self, _: &[u8]) { unreachable!() } fn write_u64(&mut self, v: u64) { self.0 = v } }

#[derive(Default)]
pub struct Index { parent: Vec<u32>, at: Vec<u32>, len: Vec<u16>, flags: Vec<u8>, time: Vec<u32>, names: Vec<u8>, lower: Vec<u8>, map: HashMap<u64, u32, BuildHasherDefault<Same>>, pub dead: usize }

pub struct Found { pub name: String, pub attr: u32, pub tag: u32, pub time: u32 }
pub struct Hit { pub path: String, pub dir: bool, pub low: bool, pub tier: u8, pub time: u32 }

const LOW: &[&str] = &["appdata", "windows", "program files", "program files (x86)", "programdata", "node_modules", "__pycache__", "windowsapps", "recovery", "perflogs", "msocache"];

/// Lower case with the same number of bytes, so both texts share their offsets.
fn lower_into(s: &str, out: &mut Vec<u8>) {
    let mut b = [0u8; 4];
    for c in s.chars() {
        let mut l = c.to_lowercase(); let k = match (l.next(), l.next()) { (Some(k), None) if k.len_utf8() == c.len_utf8() => k, _ => c };
        out.extend_from_slice(k.encode_utf8(&mut b).as_bytes());
    }
}
pub fn lower(s: &str) -> Vec<u8> { let mut v = Vec::with_capacity(s.len()); lower_into(s, &mut v); v }
fn key(parent: u32, low: &[u8]) -> u64 {
    let mut h = 0xcbf2_9ce4_8422_2325u64 ^ (parent as u64).wrapping_mul(0x9E37_79B9_7F4A_7C15);
    for &b in low { h = (h ^ b as u64).wrapping_mul(0x100_0000_01b3); }
    h ^= h >> 32; h = h.wrapping_mul(0xD6E8_FEB8_6659_FD93); h ^ h >> 32
}
fn find(hay: &[u8], needle: &[u8]) -> Option<usize> {
    let n = needle.len(); if n == 0 || hay.len() < n { return None; } let first = needle[0];
    (0..=hay.len() - n).find(|&i| hay[i] == first && &hay[i..i + n] == needle)
}
fn word_start(orig: &[u8], hay: &[u8], needle: &[u8]) -> bool {
    let mut from = 0;
    while let Some(i) = find(&hay[from..], needle) {
        let i = i + from; if i == 0 { return true; }
        let (p, c) = (orig[i - 1], orig[i]); if (p < 128 && !p.is_ascii_alphanumeric()) || (p.is_ascii_lowercase() && c.is_ascii_uppercase()) { return true; }
        from = i + 1;
    }
    false
}

impl Index {
    pub fn count(&self) -> usize { self.parent.len() - self.dead }
    pub fn total(&self) -> usize { self.parent.len() }
    fn low_name(&self, i: usize) -> &[u8] { let a = self.at[i] as usize; &self.lower[a..a + self.len[i] as usize] }
    fn name(&self, i: usize) -> &[u8] { let a = self.at[i] as usize; &self.names[a..a + self.len[i] as usize] }
    fn put_name(&mut self, name: &str) -> (u32, u16) { let at = self.names.len() as u32; self.names.extend_from_slice(name.as_bytes()); lower_into(name, &mut self.lower); (at, name.len() as u16) }
    fn is_low(&self, parent: u32, name: &str, attr: u32) -> bool {
        if parent == NONE { return false; } if self.flags[parent as usize] & F_LOW != 0 || attr & (HIDDEN | SYSTEM) != 0 { return true; }
        attr & DIR != 0 && (name.starts_with('.') || name.starts_with('$') || LOW.iter().any(|l| l.eq_ignore_ascii_case(name)))
    }
    pub fn add(&mut self, parent: u32, name: &str, attr: u32, time: u32) -> u32 {
        let i = self.parent.len() as u32; let low = self.is_low(parent, name, attr); let (at, len) = self.put_name(name);
        self.parent.push(parent); self.at.push(at); self.len.push(len); self.time.push(time); self.flags.push(if attr & DIR != 0 { F_DIR } else { 0 } | if low { F_LOW } else { 0 }); i
    }
    pub fn link(&mut self) { self.map.reserve(self.parent.len()); for i in 0..self.parent.len() { let k = key(self.parent[i], self.low_name(i)); self.map.insert(k, i as u32); } self.fit(); }
    fn fit(&mut self) { self.parent.shrink_to_fit(); self.at.shrink_to_fit(); self.len.shrink_to_fit(); self.flags.shrink_to_fit(); self.time.shrink_to_fit(); self.names.shrink_to_fit(); self.lower.shrink_to_fit(); }
    fn child(&self, parent: u32, low: &[u8]) -> Option<u32> { let i = *self.map.get(&key(parent, low))?; (self.flags[i as usize] & F_DEAD == 0 && self.parent[i as usize] == parent && self.low_name(i as usize) == low).then_some(i) }
    /// "C:\Users\name", without a slash at the end.
    pub fn locate(&self, path: &str) -> Option<u32> { let mut at = NONE; for p in path.split('\\').filter(|p| !p.is_empty()) { at = self.child(at, &lower(p))?; } (at != NONE).then_some(at) }
    fn alive(&self, i: usize, inside: u32) -> bool {
        let (mut i, mut found) = (i, inside == NONE);
        loop { if self.flags[i] & F_DEAD != 0 { return false; } let p = self.parent[i]; if p == NONE { return found; } if p == inside { found = true; } i = p as usize; }
    }
    pub fn path(&self, i: u32) -> String {
        let mut parts = vec![]; let mut i = i; while i != NONE { parts.push(i as usize); i = self.parent[i as usize]; }
        let mut s = String::new(); for (n, &p) in parts.iter().rev().enumerate() { if n > 0 { s.push('\\'); } s.push_str(std::str::from_utf8(self.name(p)).unwrap_or("?")); } s
    }

    // ---- changes on the disk
    pub fn remove(&mut self, path: &str) {
        if let Some(i) = self.locate(path) { let k = key(self.parent[i as usize], self.low_name(i as usize)); self.map.remove(&k); self.flags[i as usize] |= F_DEAD; self.dead += 1; }
    }
    /// The entry keeps its number, so everything inside a renamed folder follows.
    pub fn rename(&mut self, old: &str, new: &str) -> bool {
        let Some(i) = self.locate(old) else { return false }; let Some((dir, name)) = new.rsplit_once('\\') else { return false }; let Some(p) = self.locate(dir) else { return false };
        self.remove_target(p, name, i); let k = key(self.parent[i as usize], self.low_name(i as usize)); self.map.remove(&k); let (at, len) = self.put_name(name);
        self.parent[i as usize] = p; self.at[i as usize] = at; self.len[i as usize] = len; let k = key(p, self.low_name(i as usize)); self.map.insert(k, i); true
    }
    /// Renaming onto an existing file replaces it, the way most programs save.
    fn remove_target(&mut self, p: u32, name: &str, but: u32) { if let Some(o) = self.child(p, &lower(name)) { if o != but { self.flags[o as usize] |= F_DEAD; self.dead += 1; } } }
    pub fn insert(&mut self, path: &str, attr: u32, time: u32) {
        let Some((dir, name)) = path.rsplit_once('\\') else { return }; let Some(p) = self.locate(dir) else { return }; if self.child(p, &lower(name)).is_none() { self.join(p, name, attr, time); }
    }
    fn join(&mut self, p: u32, name: &str, attr: u32, time: u32) -> u32 { let i = self.add(p, name, attr, time); let k = key(p, self.low_name(i as usize)); self.map.insert(k, i); i }

    // ---- searching
    /// Every word has to be in the name, or, for all but one of them, in the name of a folder around it.
    fn tier(&self, i: usize, whole: &[u8], words: &[Vec<u8>]) -> Option<u8> {
        let hay = self.low_name(i);
        if let Some(at) = find(hay, whole) {
            if at == 0 { let rest = &hay[whole.len()..]; return Some(if rest.is_empty() || (rest[0] == b'.' && find(&rest[1..], b".").is_none()) { 5 } else { 4 }); }
            return Some(if word_start(self.name(i), hay, whole) { 3 } else { 1 });
        }
        if words.len() < 2 { return None; } let inside = words.iter().filter(|w| find(hay, w).is_some()).count(); if inside == words.len() { return Some(2); } if inside == 0 { return None; }
        words.iter().filter(|w| find(hay, w).is_none()).all(|w| { let mut p = self.parent[i]; while p != NONE { if find(self.low_name(p as usize), w).is_some() { return true; } p = self.parent[p as usize]; } false }).then_some(0)
    }
    pub fn search(&self, query: &str, scope: Option<&str>, limit: usize) -> Vec<Hit> {
        let whole = lower(query.trim()); let words: Vec<Vec<u8>> = whole.split(|b| *b == b' ').filter(|w| !w.is_empty()).map(|w| w.to_vec()).collect(); if words.is_empty() || limit == 0 { return vec![]; }
        let inside = match scope { None => NONE, Some(s) => match self.locate(s) { Some(i) => i, None => return vec![] } };
        let n = self.parent.len(); let threads = std::thread::available_parallelism().map_or(4, |c| c.get()).clamp(1, 8); let part = n / threads + 1;
        let mut all: Vec<(u64, u32)> = std::thread::scope(|s| {
            let jobs: Vec<_> = (0..threads).map(|t| { let (whole, words) = (&whole, &words); s.spawn(move || {
                let mut best: Vec<(u64, u32)> = Vec::with_capacity(limit * 4); let mut bar = 0u64;
                for i in t * part..((t + 1) * part).min(n) {
                    if self.flags[i] & F_DEAD != 0 { continue; } let Some(tier) = self.tier(i, whole, words) else { continue };
                    // Yours before the system's, then the better kind of match, then the newest.
                    let score = ((self.flags[i] & F_LOW == 0) as u64) << 40 | (tier as u64) << 34 | ((self.flags[i] & F_DIR != 0) as u64) << 33 | self.time[i] as u64;
                    if score <= bar || self.parent[i] == NONE || !self.alive(i, inside) { continue; } best.push((score, i as u32));
                    if best.len() >= limit * 4 { best.sort_unstable_by(|a, b| b.cmp(a)); best.truncate(limit); bar = best[limit - 1].0; }
                }
                best }) }).collect();
            jobs.into_iter().flat_map(|j| j.join().unwrap()).collect()
        });
        all.sort_unstable_by(|a, b| b.cmp(a)); all.truncate(limit);
        all.into_iter().map(|(s, i)| { let f = self.flags[i as usize]; Hit { path: self.path(i), dir: f & F_DIR != 0, low: f & F_LOW != 0, tier: (s >> 34 & 7) as u8, time: self.time[i as usize] } }).collect()
    }
}

/// What is at this path now with everything inside it, folders before their contents. Reads the disk, so never call it with the index locked.
pub fn discover(path: &str) -> Vec<(String, u32, u32)> {
    let mut d: AttrData = unsafe { std::mem::zeroed() }; if unsafe { GetFileAttributesExW(wide(path).as_ptr(), 0, &mut d) } == 0 { return vec![]; }
    let mut all = vec![(path.to_string(), d.attr, seconds(d.written))]; if d.attr & DIR == 0 || d.attr & REPARSE != 0 { return all; }
    let mut todo = vec![path.to_string()];
    while let Some(dir) = todo.pop() { list(&dir, |f| { let p = format!("{dir}\\{}", f.name); if enter(&dir, &f) { todo.push(p.clone()); } all.push((p, f.attr, f.time)); }); }
    all
}
/// Folders worth looking into: no links to elsewhere (cloud folders are fine), no recycle bin, not Windows' own spare copies.
fn enter(parent: &str, f: &Found) -> bool {
    if f.attr & DIR == 0 || (f.attr & REPARSE != 0 && matches!(f.tag, 0xA000_0003 | 0xA000_000C)) { return false; }
    !(parent.len() == 2 && (f.name.eq_ignore_ascii_case("$Recycle.Bin") || f.name.eq_ignore_ascii_case("System Volume Information"))) && !(f.name.eq_ignore_ascii_case("WinSxS") && parent.len() == 10)
}
pub fn list(path: &str, mut each: impl FnMut(Found)) {
    let p = wide(&format!("{path}\\*")); let mut d: FindData = unsafe { std::mem::zeroed() };
    let h = unsafe { FindFirstFileExW(p.as_ptr(), 1, &mut d, 0, std::ptr::null_mut(), 2) }; if h == INVALID { return; }
    loop {
        let n = d.name.iter().position(|c| *c == 0).unwrap_or(260); let s = &d.name[..n];
        // Names that are not proper text could not be opened by that text either.
        if s != [46] && s != [46, 46] { if let Ok(name) = String::from_utf16(s) { if !name.contains(['\n', '\t', '\r']) { each(Found { name, attr: d.attr, tag: d.tag, time: seconds(d.written) }); } } }
        if unsafe { FindNextFileW(h, &mut d) } == 0 { break; }
    }
    unsafe { FindClose(h); }
}

/// Reads all folders of these drives with a few threads.
pub fn scan(drives: &[String], threads: usize) -> Index {
    struct Work { todo: Vec<(u32, String)>, busy: usize }
    let index = Mutex::new(Index::default()); let work = Mutex::new(Work { todo: vec![], busy: 0 }); let more = Condvar::new();
    for d in drives { let i = index.lock().unwrap().add(NONE, d, DIR, 0); work.lock().unwrap().todo.push((i, d.clone())); }
    std::thread::scope(|s| for _ in 0..threads { s.spawn(|| {
        polite(); let mut found = vec![];
        loop {
            let (i, path) = { let mut w = work.lock().unwrap(); loop { if let Some(t) = w.todo.pop() { w.busy += 1; break t; } if w.busy == 0 { more.notify_all(); return; } w = more.wait(w).unwrap(); } };
            found.clear(); list(&path, |f| found.push(f)); let mut next = vec![];
            { let mut x = index.lock().unwrap(); for f in &found { let c = x.add(i, &f.name, f.attr, f.time); if enter(&path, f) { next.push((c, format!("{path}\\{}", f.name))); } } }
            let mut w = work.lock().unwrap(); w.todo.append(&mut next); w.busy -= 1; more.notify_all();
        }
    }); });
    let mut x = index.into_inner().unwrap(); x.link(); x
}

#[cfg(test)]
mod tests {
    use super::*;
    fn sample() -> Index {
        let mut x = Index::default(); let c = x.add(NONE, "C:", DIR, 0); let u = x.add(c, "Users", DIR, 1); let g = x.add(u, "Glass Desktop", DIR, 5); x.add(g, "GlassDesktop.exe", 0, 9); x.add(g, "settings.json", 0, 8); x.add(g, "myglass.txt", 0, 7);
        let w = x.add(c, "Windows", DIR, 1); x.add(w, "glass.dll", 0, 99); x.add(u, "Größe ÄÖ.txt", 0, 3); x.link(); x
    }
    fn names(x: &Index, q: &str, s: Option<&str>) -> Vec<String> { x.search(q, s, 10).into_iter().map(|h| h.path.rsplit('\\').next().unwrap().to_string()).collect() }
    #[test] fn order() { assert_eq!(names(&sample(), "glass", None), ["Glass Desktop", "GlassDesktop.exe", "myglass.txt", "glass.dll"]); }
    #[test] fn words_and_folders() { let x = sample(); assert_eq!(names(&x, "desktop json", None), ["settings.json"]); assert_eq!(names(&x, "größe", None), ["Größe ÄÖ.txt"]); assert_eq!(names(&x, "äö", None), ["Größe ÄÖ.txt"]); assert!(names(&x, "nothing", None).is_empty()); }
    #[test] fn scope() { let x = sample(); assert_eq!(names(&x, "glass", Some(r"c:\windows")), ["glass.dll"]); assert!(names(&x, "glass", Some(r"C:\gone")).is_empty()); }
    #[test] fn changes() {
        let mut x = sample(); assert!(x.rename(r"C:\Users\Glass Desktop", r"C:\Users\Other")); assert_eq!(x.path(x.locate(r"C:\users\other\settings.json").unwrap()), r"C:\Users\Other\settings.json");
        assert!(x.rename(r"C:\Users\Other\settings.json", r"C:\Users\Other\myglass.txt")); assert_eq!(names(&x, "myglass", None).len(), 1);
        x.remove(r"C:\Users\Other"); assert!(names(&x, "glassdesktop", None).is_empty()); assert_eq!(names(&x, "glass", None), ["glass.dll"]);
    }
    #[test] fn insert() { let mut x = sample(); x.insert(r"C:\Users\New", DIR, 1); x.insert(r"C:\Users\New\inside.txt", 0, 2); x.insert(r"C:\Users\New\inside.txt", 0, 2); x.insert(r"C:\gone\no.txt", 0, 2); assert_eq!(names(&x, "inside", None), ["inside.txt"]); assert!(names(&x, "no.txt", None).is_empty()); }
    #[test] fn real_folder() {
        let d = std::env::temp_dir().join(format!("glassfiles-{}", std::process::id())); std::fs::create_dir_all(d.join("a/b")).unwrap(); std::fs::write(d.join("a/b/Deep File.txt"), "x").unwrap(); let p = d.to_str().unwrap().to_string();
        let mut x = scan(&[p.clone()], 2); assert_eq!(x.search("deep", None, 5).len(), 1); let all = discover(&p); assert_eq!((all.len(), all[0].0 == p), (4, true)); drop(std::fs::write(d.join("a/new.txt"), "x")); x.map.clear(); x.link(); assert_eq!(x.count(), 4);
        std::fs::remove_file(d.join("a/b/Deep File.txt")).unwrap(); std::fs::remove_file(d.join("a/new.txt")).unwrap(); std::fs::remove_dir(d.join("a/b")).unwrap(); std::fs::remove_dir(d.join("a")).unwrap(); std::fs::remove_dir(d).unwrap();
    }
}
