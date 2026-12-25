//! The few Windows calls this needs, declared by hand: no packages to download.
#![allow(non_snake_case, clippy::upper_case_acronyms)]
use std::ffi::c_void;

pub type H = *mut c_void;
pub const INVALID: H = -1isize as H;
pub const DIR: u32 = 0x10;
pub const HIDDEN: u32 = 2;
pub const SYSTEM: u32 = 4;
pub const REPARSE: u32 = 0x400;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct FindData { pub attr: u32, pub created: [u32; 2], pub read: [u32; 2], pub written: [u32; 2], pub size: [u32; 2], pub tag: u32, pub res: u32, pub name: [u16; 260], pub alt: [u16; 14] }
#[repr(C)]
pub struct AttrData { pub attr: u32, pub created: [u32; 2], pub read: [u32; 2], pub written: [u32; 2], pub size: [u32; 2] }

#[link(name = "kernel32")]
extern "system" {
    pub fn FindFirstFileExW(p: *const u16, level: i32, d: *mut FindData, op: i32, filter: *mut c_void, flags: u32) -> H;
    pub fn FindNextFileW(h: H, d: *mut FindData) -> i32;
    pub fn FindClose(h: H) -> i32;
    pub fn GetFileAttributesExW(p: *const u16, level: i32, d: *mut AttrData) -> i32;
    pub fn GetLogicalDrives() -> u32;
    pub fn GetDriveTypeW(p: *const u16) -> u32;
    pub fn CreateFileW(p: *const u16, access: u32, share: u32, sec: *mut c_void, how: u32, flags: u32, t: H) -> H;
    pub fn ReadDirectoryChangesW(h: H, buf: *mut c_void, len: u32, tree: i32, filter: u32, got: *mut u32, ov: *mut c_void, done: *mut c_void) -> i32;
    pub fn GetCurrentThread() -> H;
    pub fn SetThreadPriority(t: H, p: i32) -> i32;
}

/// NUL-terminated, with the prefix that lifts the 260 character limit.
pub fn wide(path: &str) -> Vec<u16> { r"\\?\".encode_utf16().chain(path.encode_utf16()).chain(Some(0)).collect() }
/// Seconds since 1970.
pub fn seconds(t: [u32; 2]) -> u32 { let v = (t[1] as u64) << 32 | t[0] as u64; (v / 10_000_000).saturating_sub(11_644_473_600).min(u32::MAX as u64) as u32 }
pub fn polite() { unsafe { SetThreadPriority(GetCurrentThread(), -1); } }
pub fn fixed_drives() -> Vec<String> {
    let bits = unsafe { GetLogicalDrives() };
    (0..26).filter(|i| bits >> i & 1 == 1).map(|i| format!("{}:", (b'A' + i as u8) as char)).filter(|d| { let p: Vec<u16> = format!("{d}\\").encode_utf16().chain(Some(0)).collect(); unsafe { GetDriveTypeW(p.as_ptr()) == 3 } }).collect()
}
