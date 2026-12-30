//! Linux: a higher priority for the threads that make the sound, asked of RealtimeKit (27 Dec 2026, first real Linux).
//! A normal user may not give a thread real time nor a negative nice (`ulimit -r` and `ulimit -e` are 0), so
//! `pthread_setschedparam` in mixer.rs is refused on a PC as it comes. RealtimeKit (the service PipeWire and
//! PulseAudio use, there on every desktop) gives it to who asks on the system bus.
//!
//! The nice is asked, not real time: RealtimeKit's real time comes with a limit of 200 ms of work without sleeping,
//! past which the kernel KILLS the thread, and a mixer under a full organ on a slow PC may get there.
//!
//! The engine has no D-Bus library: the call is made by the system's own tool (`busctl` of systemd, else `gdbus` of
//! GLib), once per thread, from a thread of its own so that nobody making sound ever waits for it. No tool, no
//! service, or a refusal: the thread keeps the priority it had and one line on the error output says why.

/// The nice asked: the lowest RealtimeKit gives as it comes (`MinNiceLevel`), under the −11 of PipeWire's own threads.
#[cfg(any(target_os = "linux", test))]
pub(crate) const NICE: i32 = -15;

/// The most threads this asks for within `BURST_SECONDS`: two engines of seven mixers and the thread feeding the card,
/// because an organ recorded at another rate than the card's starts the audio again a few seconds after the first
/// start (28 Dec 2026, the laptop: with 12 the second engine had four threads asked for and the rest never). Under the
/// number RealtimeKit serves one user in one burst (25 in 20 s as it comes), which the other programs of the user
/// share. A thread past this number waits for the next burst, it is not forgotten.
#[cfg(any(target_os = "linux", test))]
pub(crate) const MOST_THREADS: usize = 16;
#[cfg(any(target_os = "linux", test))]
pub(crate) const BURST_SECONDS: f64 = 20.0;
/// The threads that may wait their turn: a program that mixes from many threads (the tests) fills this and no more.
#[cfg(any(target_os = "linux", test))]
pub(crate) const MOST_WAITING: usize = 64;
/// The times one thread is asked for again after RealtimeKit said it was busy.
#[cfg(any(target_os = "linux", test))]
pub(crate) const MOST_TRIES: u32 = 3;

/// The seconds to wait before one more thread may be asked for at `now` (seconds on any steady clock); 0 = now, and
/// it is counted. `burst` = when the burst began and how many were asked in it.
#[cfg(any(target_os = "linux", test))]
pub(crate) fn wait_to_ask(burst: &mut (f64, usize), now: f64) -> f64 {
    if now - burst.0 >= BURST_SECONDS {
        *burst = (now, 0);
    }
    if burst.1 < MOST_THREADS {
        burst.1 += 1;
        0.0
    } else {
        burst.0 + BURST_SECONDS - now
    }
}

/// RealtimeKit refused at `now` because it had served too many: its own burst is not seen from here, so nothing
/// more is asked for a whole burst from now.
#[cfg(any(target_os = "linux", test))]
pub(crate) fn burst_is_full(burst: &mut (f64, usize), now: f64) {
    *burst = (now, MOST_THREADS);
}

/// Whether a refusal is one that passes by itself: RealtimeKit refuses when the user has asked too much in its burst
/// or has too many threads raised at once (25 as it comes; those of an engine just closed are still counted for a
/// moment, and so are PipeWire's). gdbus says of it «Device or resource busy», busctl only «Access denied» (28 Dec
/// 2026, the laptop: five threads of a second engine given up for that word). «Access denied» is also what a system
/// that never allows it says: `MOST_TRIES` ends that. No service or no tool stays a refusal at once.
#[cfg(any(target_os = "linux", test))]
pub(crate) fn passes_by_itself(why: &str) -> bool {
    let why = why.to_ascii_lowercase();
    why.contains("busy") || why.contains("access denied") || why.contains("accessdenied")
}

#[cfg(any(target_os = "linux", test))]
const SERVICE: &str = "org.freedesktop.RealtimeKit1";
#[cfg(any(target_os = "linux", test))]
const OBJECT: &str = "/org/freedesktop/RealtimeKit1";

/// The command lines that ask RealtimeKit to give thread `tid` of process `pid` the nice `nice`, the first that
/// works wins. The method «WithPID» is the one a tool can call for another process of the same user. The negative
/// number never stands where a tool would read it as an option: after `--` for busctl, inside a typed value for gdbus.
#[cfg(any(target_os = "linux", test))]
pub(crate) fn commands(pid: u32, tid: u64, nice: i32) -> [Vec<String>; 2] {
    let text = |words: &[&str]| words.iter().map(|w| w.to_string()).collect::<Vec<_>>();
    let (pid, tid, nice) = (pid.to_string(), tid.to_string(), nice.to_string());
    [
        text(&["busctl", "--system", "--", "call", SERVICE, OBJECT, SERVICE, "MakeThreadHighPriorityWithPID", "tti", &pid, &tid, &nice]),
        text(&[
            "gdbus", "call", "--system", "--dest", SERVICE, "--object-path", OBJECT,
            "--method", &format!("{SERVICE}.MakeThreadHighPriorityWithPID"),
            &format!("uint64 {pid}"), &format!("uint64 {tid}"), &format!("int32 {nice}"),
        ]),
    ]
}

/// A thread waiting to be asked for.
#[cfg(target_os = "linux")]
struct Waiting {
    tid: u64,
    name: String,
    tries: u32,
}

/// The threads waiting, and whether the thread that asks for them is there.
#[cfg(target_os = "linux")]
static WAITING: std::sync::Mutex<(std::collections::VecDeque<Waiting>, bool)> = std::sync::Mutex::new((std::collections::VecDeque::new(), false));

/// Asks the higher priority for the calling thread; returns at once. `RIPIENO_RTKIT=0` turns it off.
///
/// The threads are asked for one after the other by one thread of this module, in the order they came: one past the
/// burst waits for the next, one RealtimeKit was too busy for is asked again later, one that has ended meanwhile
/// (the engine replaced when the audio starts again) is left out.
#[cfg(target_os = "linux")]
pub(crate) fn ask_for_this_thread() {
    if std::env::var_os("RIPIENO_RTKIT").is_some_and(|v| v == "0") {
        return;
    }
    let Some(tid) = thread_id() else { return };
    let name = std::thread::current().name().unwrap_or("?").to_string();
    let mut waiting = WAITING.lock().unwrap_or_else(|e| e.into_inner());
    if waiting.0.len() >= MOST_WAITING {
        return;
    }
    waiting.0.push_back(Waiting { tid, name, tries: 0 });
    if !waiting.1 {
        waiting.1 = std::thread::Builder::new().name("Ripieno priorita".into()).spawn(serve).is_ok();
        if !waiting.1 {
            waiting.0.clear(); // no thread to ask with: everyone keeps the priority it has
        }
    }
}

/// The thread that asks: until nobody waits.
#[cfg(target_os = "linux")]
fn serve() {
    use std::sync::{Mutex, OnceLock};
    use std::time::{Duration, Instant};

    static START: OnceLock<Instant> = OnceLock::new();
    static BURST: Mutex<(f64, usize)> = Mutex::new((0.0, 0));
    let now = || START.get_or_init(Instant::now).elapsed().as_secs_f64();
    let alive = |tid: u64| std::path::Path::new(&format!("/proc/self/task/{tid}")).exists();
    let pid = std::process::id();
    loop {
        let asked = {
            let mut waiting = WAITING.lock().unwrap_or_else(|e| e.into_inner());
            match waiting.0.pop_front() {
                Some(asked) => asked,
                None => {
                    waiting.1 = false;
                    return;
                }
            }
        };
        loop {
            let wait = wait_to_ask(&mut BURST.lock().unwrap_or_else(|e| e.into_inner()), now());
            if wait <= 0.0 {
                break;
            }
            std::thread::sleep(Duration::from_secs_f64(wait + 0.05));
        }
        let Waiting { tid, name, tries } = asked;
        if !alive(tid) {
            continue;
        }
        match ask(pid, tid) {
            Ok(tool) => eprintln!("Ripieno: thread {tid} «{name}»: nice {NICE} from RealtimeKit ({tool})"),
            Err(why) if passes_by_itself(&why) && tries + 1 < MOST_TRIES => {
                burst_is_full(&mut BURST.lock().unwrap_or_else(|e| e.into_inner()), now());
                eprintln!("Ripieno: thread {tid} «{name}»: RealtimeKit is busy, asked again in {BURST_SECONDS:.0} s");
                WAITING.lock().unwrap_or_else(|e| e.into_inner()).0.push_back(Waiting { tid, name, tries: tries + 1 });
            }
            Err(why) => eprintln!("Ripieno: thread {tid} «{name}»: priority not raised ({why})"),
        }
    }
}

/// One call to RealtimeKit for thread `tid`: the tool that did it, or why not.
#[cfg(target_os = "linux")]
fn ask(pid: u32, tid: u64) -> Result<String, String> {
    use std::process::{Command, Stdio};
    for command in commands(pid, tid, NICE) {
        // The system's tool with the system's libraries, not those an AppImage carries
        let run = Command::new(&command[0]).args(&command[1..]).env_remove("LD_LIBRARY_PATH")
            .stdin(Stdio::null()).stdout(Stdio::null()).stderr(Stdio::piped()).output();
        match run {
            Ok(done) if done.status.success() => return Ok(command[0].clone()),
            Ok(done) => {
                // RealtimeKit answered: the other tool would only be told the same, and count as one more asked
                return Err(format!("{}: {}", command[0], String::from_utf8_lossy(&done.stderr).trim()));
            }
            Err(_) => {} // this tool is not there: the next one
        }
    }
    Err("no busctl and no gdbus on this system".into())
}

/// The kernel's number of the calling thread (what /proc and RealtimeKit call it); None on a processor not listed.
#[cfg(target_os = "linux")]
fn thread_id() -> Option<u64> {
    use std::ffi::c_long;
    #[cfg(target_arch = "x86_64")]
    const SYS_GETTID: c_long = 186;
    #[cfg(target_arch = "aarch64")]
    const SYS_GETTID: c_long = 178;
    #[cfg(any(target_arch = "x86", target_arch = "arm"))]
    const SYS_GETTID: c_long = 224;
    #[cfg(not(any(target_arch = "x86_64", target_arch = "aarch64", target_arch = "x86", target_arch = "arm")))]
    const SYS_GETTID: c_long = -1;
    unsafe extern "C" {
        fn syscall(number: c_long, ...) -> c_long;
    }
    if SYS_GETTID < 0 {
        return None;
    }
    u64::try_from(unsafe { syscall(SYS_GETTID) }).ok().filter(|t| *t > 0)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_negative_nice_is_never_where_a_tool_reads_an_option() {
        let [busctl, gdbus] = commands(4321, 4330, NICE);
        assert_eq!(busctl[0], "busctl");
        let end = busctl.iter().position(|w| w == "--").expect("busctl: -- before the verb");
        assert!(busctl.iter().position(|w| w == "-15").unwrap() > end);
        assert_eq!(&busctl[busctl.len() - 4..], ["tti", "4321", "4330", "-15"]);
        assert_eq!(gdbus[0], "gdbus");
        assert_eq!(&gdbus[gdbus.len() - 3..], ["uint64 4321", "uint64 4330", "int32 -15"]);
        assert!(gdbus.iter().skip(1).all(|w| !w.starts_with("-1")));
        assert!(gdbus.contains(&"org.freedesktop.RealtimeKit1.MakeThreadHighPriorityWithPID".to_string()));
    }

    #[test]
    fn a_thread_past_the_burst_waits_for_the_next_one() {
        let mut burst = (0.0, 0);
        assert!((0..MOST_THREADS).all(|_| wait_to_ask(&mut burst, 1.0) == 0.0));
        assert_eq!(wait_to_ask(&mut burst, 2.0), BURST_SECONDS - 2.0, "a program mixing from many threads at once stops here");
        assert!(wait_to_ask(&mut burst, BURST_SECONDS - 0.1) > 0.0);
        // waited: it is asked, and so are the threads of another organ later
        assert!((0..8).all(|_| wait_to_ask(&mut burst, BURST_SECONDS + 0.05) == 0.0));
    }

    #[test]
    fn two_engines_started_one_after_the_other_are_all_asked_for_at_once() {
        // The audio started again at the load of an organ at another rate than the card's (28 Dec 2026)
        let mut burst = (0.0, 0);
        assert!((0..8).all(|_| wait_to_ask(&mut burst, 0.5) == 0.0));
        assert!((0..8).all(|_| wait_to_ask(&mut burst, 6.0) == 0.0));
    }

    #[test]
    fn busy_is_asked_again_a_burst_later_and_no_other_refusal_is() {
        assert!(passes_by_itself("busctl: Call failed: Device or resource busy"));
        assert!(passes_by_itself("gdbus: Error: GDBus.Error:org.freedesktop.DBus.Error.AccessDenied: Device or resource busy"));
        assert!(!passes_by_itself("busctl: Call failed: The name org.freedesktop.RealtimeKit1 was not provided by any .service files"));
        assert!(passes_by_itself("busctl: Call failed: Access denied"), "busctl's own words for the same refusal");
        assert!(!passes_by_itself("no busctl and no gdbus on this system"));
        let mut burst = (0.0, 3);
        burst_is_full(&mut burst, 7.0);
        assert_eq!(wait_to_ask(&mut burst, 7.0), BURST_SECONDS);
        assert_eq!(wait_to_ask(&mut burst, 7.0 + BURST_SECONDS), 0.0);
    }

    #[test]
    fn the_nice_asked_is_one_realtimekit_gives() {
        assert!((-15..0).contains(&NICE));
        assert!(MOST_THREADS >= 16, "two engines of seven mixers and the thread of the card");
        assert!(MOST_THREADS < 25, "what RealtimeKit serves one user in a burst");
        assert!(MOST_WAITING >= MOST_THREADS && MOST_TRIES >= 2);
    }
}
