//! Finds files by name for Glass Desktop. Reads folder names as the user who started it, keeps them in memory only, writes nothing
//! to disk and talks to nobody but the program that started it. Ends when that program does.
//!
//! In:  number, limit, folder (or empty), text; separated by tabs.
//! Out: "ready" and the number of names; or the number and the count, then per hit: d|f, 0|1 (system), kind of match, seconds, path.
mod index;
mod win;
use index::*;
use std::io::{BufRead, Write};
use std::sync::{mpsc, Arc, Mutex, RwLock};
use std::time::{Duration, Instant};
use win::*;

enum News { Added(String), Gone(String), Renamed(String, String), Missed }

/// Tells about names that come and go on a drive.
fn watch(drive: String, tell: mpsc::Sender<News>) {
    let root: Vec<u16> = format!("{drive}\\").encode_utf16().chain(Some(0)).collect();
    let h = unsafe { CreateFileW(root.as_ptr(), 1, 7, std::ptr::null_mut(), 3, 0x0200_0000, std::ptr::null_mut()) }; if h == INVALID { return; }
    let mut buf = vec![0u32; 128 * 1024]; let mut old = String::new();
    loop {
        let mut got = 0u32; if unsafe { ReadDirectoryChangesW(h, buf.as_mut_ptr().cast(), (buf.len() * 4) as u32, 1, 3, &mut got, std::ptr::null_mut(), std::ptr::null_mut()) } == 0 { std::thread::sleep(Duration::from_secs(5)); got = 0; }
        if got == 0 { if tell.send(News::Missed).is_err() { return; } continue; }
        let mut at = 0usize;
        loop {
            let (next, what, bytes) = (buf[at / 4] as usize, buf[at / 4 + 1], buf[at / 4 + 2] as usize);
            let name = unsafe { std::slice::from_raw_parts((buf.as_ptr() as *const u8).add(at + 12) as *const u16, bytes / 2) };
            if let Ok(n) = String::from_utf16(name) {
                let p = format!("{drive}\\{n}");
                let news = match what { 1 => Some(News::Added(p)), 2 => Some(News::Gone(p)), 4 => { old = p; None } 5 => Some(News::Renamed(std::mem::take(&mut old), p)), _ => None };
                if let Some(n) = news { if tell.send(n).is_err() { return; } }
            }
            if next == 0 { break; } at += next;
        }
    }
}
fn say(out: &Mutex<std::io::Stdout>, text: &str) { let mut o = out.lock().unwrap(); if o.write_all(text.as_bytes()).and_then(|_| o.flush()).is_err() { std::process::exit(0); } }

fn main() {
    let index: Arc<RwLock<Option<Index>>> = Arc::default(); let out = Arc::new(Mutex::new(std::io::stdout()));
    { let (index, out) = (index.clone(), out.clone()); std::thread::spawn(move || {
        polite(); let drives = fixed_drives(); let threads = std::thread::available_parallelism().map_or(4, |c| c.get() / 2).clamp(2, 4); let (tell, news) = mpsc::channel();
        for d in &drives { let (d, t) = (d.clone(), tell.clone()); std::thread::spawn(move || { polite(); watch(d, t) }); }
        let read = || { let t = Instant::now(); let x = scan(&drives, threads); let n = x.count(); *index.write().unwrap() = Some(x); say(&out, &format!("ready\t{n}\t{}\n", t.elapsed().as_millis())); Instant::now() };
        let mut last = read(); let mut missed = false;
        loop {
            // What changed during the reading waits in the channel and is applied now; doing one twice does no harm.
            let first = match news.recv_timeout(Duration::from_secs(20)) { Ok(n) => Some(n), Err(mpsc::RecvTimeoutError::Timeout) => None, Err(_) => return };
            if let Some(n) = first {
                std::thread::sleep(Duration::from_millis(150));
                // One short lock per change, and none while the disk is read: a question must never wait for it.
                let change = |f: &mut dyn FnMut(&mut Index)| f(index.write().unwrap().as_mut().unwrap());
                let appear = |p: &str| { if index.read().unwrap().as_ref().unwrap().locate(p).is_none() { for part in discover(p).chunks(500) { change(&mut |x| for (p, attr, time) in part { x.insert(p, *attr, *time) }); } } };
                for n in std::iter::once(n).chain(news.try_iter().take(2000)) { match n {
                    News::Added(p) => appear(&p), News::Gone(p) => change(&mut |x| x.remove(&p)), News::Missed => missed = true,
                    News::Renamed(a, b) => { let mut done = false; if !a.is_empty() { change(&mut |x| done = x.rename(&a, &b)); } if !done { appear(&b) } }
                } }
                let x = index.read().unwrap(); let x = x.as_ref().unwrap(); if x.dead > 300_000 && x.dead * 4 > x.total() { missed = true; }
            }
            if missed && last.elapsed() > Duration::from_secs(120) { missed = false; last = read(); }
        }
    }); }
    for line in std::io::stdin().lock().lines() {
        let Ok(line) = line else { break }; let mut p = line.splitn(4, '\t'); let (Some(id), Some(limit), Some(scope), Some(text)) = (p.next(), p.next(), p.next(), p.next()) else { continue };
        let lock = index.read().unwrap(); let Some(x) = lock.as_ref() else { drop(lock); say(&out, &format!("{id}\t-1\n")); continue };
        let hits = x.search(text, (!scope.is_empty()).then_some(scope.trim_end_matches('\\')), limit.parse().unwrap_or(50)); drop(lock);
        let mut s = format!("{id}\t{}\n", hits.len()); for h in hits { s += &format!("{}\t{}\t{}\t{}\t{}\n", if h.dir { 'd' } else { 'f' }, h.low as u8, h.tier, h.time, h.path); } say(&out, &s);
    }
    std::process::exit(0);
}
