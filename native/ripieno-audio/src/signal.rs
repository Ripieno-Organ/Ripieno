//! The wake-up between the engine and the C# side on Linux and macOS (20 Nov 2026).
//!
//! On Windows the engine sets Windows events that .NET waits on (`set_event` in engine.rs). Elsewhere a .NET wait
//! handle is not something native code can set, so the event lives here: the C# side creates it
//! (`ripieno_signal_new`), hands its address to the engine in place of the Windows handle and waits on it through
//! `ripieno_signal_wait` (a blocking call into native code: a garbage collection is not held up by it).
//! The lock is held only to flip a flag, never while waiting, so the audio thread that sets it never waits long.

use std::sync::{Condvar, Mutex};
use std::time::Duration;

pub struct Signal {
    on: Mutex<bool>,
    changed: Condvar,
    /// True = stays set until reset (a manual-reset event); false = one waiter takes it (an auto-reset event).
    manual: bool,
}

impl Signal {
    pub fn new(manual: bool, initially: bool) -> Signal {
        Signal { on: Mutex::new(initially), changed: Condvar::new(), manual }
    }

    pub fn set(&self, on: bool) {
        let mut state = self.on.lock().unwrap_or_else(|e| e.into_inner());
        *state = on;
        drop(state);
        if on {
            if self.manual { self.changed.notify_all() } else { self.changed.notify_one() }
        }
    }

    /// Waits until set, at most `millis` (negative = for ever). True when set (and, auto-reset, taken).
    pub fn wait(&self, millis: i32) -> bool {
        let mut state = self.on.lock().unwrap_or_else(|e| e.into_inner());
        if millis < 0 {
            while !*state {
                state = self.changed.wait(state).unwrap_or_else(|e| e.into_inner());
            }
        } else {
            let (s, _) = self
                .changed
                .wait_timeout_while(state, Duration::from_millis(millis as u64), |on| !*on)
                .unwrap_or_else(|e| e.into_inner());
            state = s;
        }
        let was = *state;
        if was && !self.manual {
            *state = false;
        }
        was
    }
}

#[cfg(test)]
mod tests {
    use super::Signal;
    use std::sync::Arc;

    #[test]
    fn auto_reset_is_taken_by_one_wait() {
        let s = Signal::new(false, true);
        assert!(s.wait(0));
        assert!(!s.wait(10));
    }

    #[test]
    fn manual_reset_stays_until_reset() {
        let s = Signal::new(true, false);
        assert!(!s.wait(5));
        s.set(true);
        assert!(s.wait(0) && s.wait(0));
        s.set(false);
        assert!(!s.wait(5));
    }

    #[test]
    fn another_thread_wakes_the_waiter() {
        let s = Arc::new(Signal::new(false, false));
        let setter = Arc::clone(&s);
        let t = std::thread::spawn(move || {
            std::thread::sleep(std::time::Duration::from_millis(20));
            setter.set(true);
        });
        assert!(s.wait(5000));
        t.join().unwrap();
    }
}
