//! Synthetic offline regression scenarios for the scene detector.
//! These are engineering expectations for constructed signals, not labels
//! for real listening sessions. Related variants are not independent trials.

use crate::{InputFormat, SampleType, detector, scene};
use std::{cell::Cell, collections::BTreeMap, f64::consts::TAU};

const RATE: usize = 48_000;
const WEB: &str = "browser.exe";
const PLAYER: &str = "Spotify.EXE";

#[derive(Clone, Copy)]
enum Source { App(&'static str), Competing, QuietPeer, SamePid, Unreadable, NoMeter }
use Source::*;

thread_local! { static INPUT: Cell<Source> = const { Cell::new(NoMeter) }; }
fn pid(i: u32) -> u32 { std::process::id().wrapping_add(i) }

pub mod audio_policy {
    use super::*;
    pub fn audible_session_peaks() -> Result<Vec<(u32, f32)>, ()> {
        let mut peaks = match INPUT.get() {
            Competing => vec![(pid(1), 0.15), (pid(2), 0.12)],
            QuietPeer => vec![(pid(2), 0.006), (pid(1), 0.14)],
            SamePid => vec![(pid(1), 0.09), (pid(1), 0.13)],
            NoMeter => return Ok(vec![]),
            _ => vec![(pid(1), 0.12)],
        };
        peaks.push((std::process::id(), 0.18)); // loopback meter
        Ok(peaks)
    }
}

pub mod process {
    use super::*;
    pub fn image_path(id: u32) -> Option<String> {
        assert!(id == pid(1) || id == pid(2));
        let file = match INPUT.get() {
            Unreadable | NoMeter => return None,
            App(file) => file,
            _ if id == pid(2) => "zoom.exe",
            _ => PLAYER,
        };
        Some(format!("fixtures/{file}"))
    }
}

#[derive(Clone, Copy)]
enum Sound {
    Heavy, Crisp, Lean, Even, Narrow, Soft, Dynamic, Paused, RoomVoice,
    MonoNoise, GatedNoise, Hum, Clicks, Short, Silent, Wobble, Strikes,
}
use Sound::*;

// All synthetic cases are generated directly as little-endian stereo PCM.
fn pcm(kind: Sound, second: usize) -> Vec<u8> {
    let mut out = Vec::with_capacity(RATE * 8);
    let mut seed = 0x19d3_c2a7_u32.wrapping_add(second as u32);
    let mut filtered = 0.0;
    for i in 0..RATE {
        seed = seed.wrapping_mul(1664525).wrapping_add(1013904223);
        let noise = f64::from(seed) / f64::from(u32::MAX) * 2.0 - 1.0;
        filtered += 0.11 * (noise - filtered);
        let t = second as f64 + i as f64 / RATE as f64;
        let sin = |hz: f64| (TAU * hz * t).sin();
        let (mid, side) = match kind {
            Silent => (0.0, 0.0),
            Hum => (sin(59.0) + 0.12 * sin(118.0), 0.0),
            MonoNoise => (noise, 0.0),
            GatedNoise => (if t % 0.47 < 0.31 { filtered } else { 0.0 }, 0.0),
            Clicks => (if t % 0.36 < 0.017 { noise } else { 0.0 }, 0.0),
            Short if second >= 2 => (0.0, 0.0),
            Paused | RoomVoice => {
                let gate = if (t + 0.07 * sin(0.71)) % 0.54 < 0.37 { 1.0 } else { 0.0 };
                let phase = TAU * 182.0 * t + 2.7 * sin(3.6);
                let v = phase.sin() * 0.55 + (phase * 3.0).sin() + (phase * 9.0).sin() * 0.42;
                let room = if matches!(kind, RoomVoice) { 0.17 * sin(731.0) } else { 0.0 };
                (gate * (0.8 + 0.2 * sin(5.4)) * v, room * gate)
            }
            _ => {
                // The relative amplitudes specify the intended tonal tilt.
                // Wobble straddles a moderately bass-heavy mix. Strikes adds
                // high-frequency bursts for 35 ms, twice per second on average.
                let (low, high, width) = match kind {
                    Crisp => (0.70, 1.10, 0.52),
                    Lean => (0.26, 0.31, 0.41),
                    Even => (0.78, 0.30, 0.45),
                    Narrow => (1.78, 0.34, 0.23),
                    Wobble => (if second % 2 == 0 { 1.19 } else { 1.54 }, 0.31, 0.49),
                    Strikes => (1.85, if t % 0.49 < 0.035 { 2.25 } else { 0.16 }, 0.51),
                    _ => (1.85, 0.32, 0.51),
                };
                let env = match kind {
                    Soft => 0.044,
                    Dynamic => 0.60 + 0.49 * sin(2.63),
                    _ => 0.84 + 0.15 * sin(1.73),
                };
                let mid = low * sin(73.0) + sin(689.0) + 0.34 * sin(1261.0) + high * sin(6301.0);
                (env * mid, env * width * (sin(1469.0) + 0.27 * sin(2947.0)))
            }
        };
        for v in [mid + side, mid - side] { out.extend_from_slice(&((v * 0.07) as f32).to_le_bytes()); }
    }
    out
}

type Goal = (&'static str, &'static str);
const BASS: Goal = ("music", "bass");
const BASE: Goal = ("base", "");
const VOICE: Goal = ("live", "");

#[derive(Clone, Copy)]
enum Timing { Fresh, DropImage, DropMeter, InitialGap, Primed }
use Timing::*;

struct Case(&'static str, &'static str, Source, Sound, Goal, Timing);

// First three groups start cold. The robustness group includes both cold
// dropouts and transitions from a ten-second bass-heavy browser segment.
const CASES: &[Case] = &[
    Case("app", "player", App(PLAYER), Heavy, BASS, Fresh),
    Case("app", "movie-over-sound", App("mpv.exe"), Heavy, ("movie", ""), Fresh),
    Case("app", "game-over-sound", App("cs2.exe"), Crisp, ("game", ""), Fresh),
    Case("app", "meeting", App("Zoom.exe"), Even, VOICE, Fresh),
    Case("app", "explicit-rule", App("desk.exe"), Heavy, ("game", ""), Fresh),
    Case("app", "quiet-peer", QuietPeer, Heavy, BASS, Fresh),
    Case("app", "two-streams", SamePid, Crisp, ("music", "bright"), Fresh),
    Case("sound", "heavy", App(WEB), Heavy, BASS, Fresh),
    Case("sound", "crisp", App(WEB), Crisp, ("music", "bright"), Fresh),
    Case("sound", "lean", App(WEB), Lean, ("music", "thin"), Fresh),
    Case("sound", "even", App(WEB), Even, ("music", ""), Fresh),
    Case("sound", "quiet-heavy", App(WEB), Soft, BASS, Fresh),
    Case("sound", "narrow-heavy", App(WEB), Narrow, BASS, Fresh),
    Case("sound", "dynamic-heavy", App(WEB), Dynamic, BASS, Fresh),
    Case("sound", "paused-voice", App(WEB), Paused, VOICE, Fresh),
    Case("sound", "voice-with-room", App(WEB), RoomVoice, VOICE, Fresh),
    Case("reject", "two-players", Competing, Heavy, BASE, Fresh),
    Case("reject", "mono-hiss", App(WEB), MonoNoise, BASE, Fresh),
    Case("reject", "gated-hiss", App(WEB), GatedNoise, BASE, Fresh),
    Case("reject", "lookalike-hum", App("SpotifyHelper.exe"), Hum, BASE, Fresh),
    Case("reject", "clicks", NoMeter, Clicks, BASE, Fresh),
    Case("reject", "two-second", NoMeter, Short, BASE, Fresh),
    Case("reject", "silence", NoMeter, Silent, BASE, Fresh),
    Case("robust", "image-gap", App(WEB), Heavy, BASS, DropImage),
    Case("robust", "meter-gap", App(WEB), Heavy, BASS, DropMeter),
    Case("robust", "late-image", App(WEB), Heavy, BASS, InitialGap),
    Case("robust", "near-boundary", App(WEB), Wobble, BASS, Primed),
    Case("robust", "short-strikes", App(WEB), Strikes, BASS, Primed),
    Case("robust", "to-crisp", App(WEB), Crisp, ("music", "bright"), Primed),
    Case("robust", "to-game", App("cs2.exe"), Heavy, ("game", ""), Primed),
    Case("robust", "to-mixed", Competing, Heavy, BASE, Primed),
    Case("robust", "to-silence", NoMeter, Silent, BASE, Primed),
];

// One tick is one second of PCM, not wall-clock or audible transition time.
fn observe(d: &mut detector::Detector, p: &mut scene::Probe, bytes: &[u8], source: Source,
           rules: &BTreeMap<String, String>) -> detector::Report {
    INPUT.set(source);
    for block in bytes.chunks(bytes.len() / 100) { p.observe(block); }
    d.poll(rules)
}

fn stable(series: &[String], target: &str) -> String {
    match series.iter().rposition(|s| s != target) {
        Some(i) if i + 1 == series.len() => "-".into(),
        Some(i) => (i + 2).to_string(),
        None => "1".into(),
    }
}

fn label(s: &str) -> &str { if s.is_empty() { "none" } else { s } }

pub fn run() {
    assert_eq!(CASES.len(), 32);
    let mut failed = Vec::new();
    let rules = BTreeMap::from([("Desk.exe".to_string(), "game".to_string())]);
    println!("group case expected prime app_miss_s scene_stable_s profile_stable_s other_scene_s other_profile_s timeline");
    for &Case(group, name, source, kind, target, timing) in CASES {
        detector::enable(true);
        let mut d = detector::Detector::resume(&Default::default(), true);
        let mut p = scene::Probe::new(InputFormat { sample_rate: RATE as u32, channels: 2, sample: SampleType::F32 });
        let mut prime = "-";
        if matches!(timing, Primed) {
            for s in 0..10 {
                let r = observe(&mut d, &mut p, &pcm(Heavy, s), App(WEB), &rules);
                prime = if (r.scene.as_str(), r.profile) == BASS { "ok" } else { "miss" };
            }
        }
        let mut scenes = Vec::new();
        let mut profiles = Vec::new();
        let mut timeline: Vec<(String, usize)> = vec![];
        let mut id_errors = 0;
        for s in 0..12 {
            let src = match timing {
                DropImage if s == 2 || s == 6 => Unreadable,
                DropMeter if s == 3 || s == 7 => NoMeter,
                InitialGap if s < 3 => Unreadable,
                _ => source,
            };
            let expected_app = match src {
                App(file) => file,
                QuietPeer | SamePid => PLAYER,
                Competing | NoMeter | Unreadable => "",
            };
            let bytes = pcm(kind, s + if matches!(timing, Primed) { 10 } else { 0 });
            let r = observe(&mut d, &mut p, &bytes, src, &rules);
            id_errors += usize::from(!r.app.eq_ignore_ascii_case(expected_app));
            let state = format!("{}/{}", r.scene, label(r.profile));
            if let Some((last, count)) = timeline.last_mut() && *last == state {
                *count += 1;
            } else {
                timeline.push((state, 1));
            }
            scenes.push(r.scene);
            profiles.push(r.profile.to_owned());
        }
        detector::enable(false);
        // Count non-neutral mismatches, including carry-over after a switch.
        // Delayed entry or no decision is shown separately by stable seconds.
        let wrong_scene = scenes.iter().filter(|x| *x != "base" && *x != target.0).count();
        let wrong_profile = profiles.iter().filter(|x| !x.is_empty() && *x != target.1).count();
        if prime == "miss" || id_errors != 0
            || scenes.last().map(String::as_str) != Some(target.0)
            || profiles.last().map(String::as_str) != Some(target.1)
            || (group == "reject" && (wrong_scene != 0 || wrong_profile != 0))
        {
            failed.push(name);
        }
        let trace = timeline.iter().map(|(x,n)| format!("{x}*{n}")).collect::<Vec<_>>().join(",");
        println!("{group} {name} {}/{} {prime} {id_errors} {} {} {wrong_scene} {wrong_profile} {trace}",
            target.0, label(target.1), stable(&scenes, target.0), stable(&profiles, target.1));
    }
    assert!(failed.is_empty(), "detection mismatches: {failed:?}");
    println!("{} synthetic scene checks passed.", CASES.len());
}
