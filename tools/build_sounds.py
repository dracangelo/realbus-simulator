#!/usr/bin/env python3
"""Builds the game's sound clips from the recordings in Assets/unity models/sounds.

The recordings are raw downloads: loops that click where they wrap, an
indicator recording with twenty clicks in it, an acceleration take that climbs
through four gears, storms with long silences. This script cuts each one into
the clip the game needs and writes it to Assets/_Game/Resources/Sounds as OGG,
where SoundLibrary loads it by name.

  * Loops are cross-faded end into start so they wrap without a click.
  * The engine-load loop is resampled to hold one engine speed, so the game can
    pitch it from the bus's real rpm (LOAD_RPM below).
  * The indicator and reverse beeper are cut on their measured click times.
  * Levels are normalised so the game's volumes mean the same for every clip.

Needs ffmpeg and numpy. Run from the project root:  python3 tools/build_sounds.py
"""
import os
import subprocess
import sys

import numpy as np

ROOT = os.path.join("Assets", "unity models", "sounds")
OUT = os.path.join("Assets", "_Game", "Resources", "Sounds")
SR = 44100

# Engine speeds the two engine loops are recorded at. A six-cylinder four-stroke
# fires three times a revolution, so rpm = firing frequency * 20.
IDLE_FIRING_HZ = 30.0      # measured: idling.mp3 is a steady 30 Hz, 600 rpm
LOAD_FIRING_HZ = 110.0     # the load loop is resampled to this, 2200 rpm


def load(rel, mono=False):
    cmd = ["ffmpeg", "-v", "error", "-i", os.path.join(ROOT, rel), "-ar", str(SR), "-ac", "1" if mono else "2",
           "-f", "f32le", "-"]
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    data = np.frombuffer(raw, dtype=np.float32).copy()
    return data.reshape(-1, 1 if mono else 2)


def cut(x, t0, t1=None):
    a = int(round(t0 * SR))
    b = len(x) if t1 is None else int(round(t1 * SR))
    return x[a:b].copy()


def fade(x, fade_in=0.0, fade_out=0.0):
    x = x.copy()
    n_in, n_out = int(fade_in * SR), int(fade_out * SR)
    if n_in:
        x[:n_in] *= np.linspace(0, 1, n_in)[:, None]
    if n_out:
        x[-n_out:] *= np.linspace(1, 0, n_out)[:, None]
    return x


def make_loop(x, crossfade):
    """Returns len(x) - crossfade samples that wrap seamlessly (equal-power blend)."""
    n = int(crossfade * SR)
    body = x[:len(x) - n].copy()
    tail = x[len(x) - n:]
    t = np.linspace(0, np.pi / 2, n)[:, None]
    body[:n] = body[:n] * np.sin(t) + tail * np.cos(t)
    return body


def rms_db(x):
    return 20 * np.log10(np.sqrt(np.mean(x ** 2)) + 1e-9)


def normalise(x, kind, level, soft=False):
    """Scales to an RMS or peak level. soft=True lets a few loud transients
    (single raindrops, a passing car) be rounded off by a tanh limiter instead of
    holding the whole loop down to keep them under full scale."""
    if kind == "rms":
        x = x * 10 ** ((level - rms_db(x)) / 20)
        if soft:
            x = 0.9 * np.tanh(x / 0.9)
    else:
        x = x * 10 ** (level / 20) / (np.abs(x).max() + 1e-9)
    peak = np.abs(x).max()
    return x * (0.97 / peak) if peak > 0.97 else x


def onsets(x, thr_db=12, gap=0.1):
    mono = x.mean(1)
    n = int(SR * 0.002)
    k = len(mono) // n
    env = 20 * np.log10(np.sqrt((mono[:k * n].reshape(k, n) ** 2).mean(1)) + 1e-9)
    floor = np.percentile(env, 20)
    times, last = [], -1e9
    for i in range(1, k):
        if env[i] - floor > thr_db >= env[i - 1] - floor and i * 0.002 - last > gap:
            times.append(i * 0.002)
            last = i * 0.002
    return times


def firing_track(x, t0, t1, lo, hi):
    """Engine firing frequency over [t0, t1], one estimate every 0.1 s."""
    mono = x.mean(1)
    win = int(0.5 * SR)
    times, freqs = [], []
    for c in np.arange(t0 + 0.25, t1 - 0.25, 0.1):
        a = int(c * SR) - win // 2
        frame = mono[a:a + win] * np.hanning(win)
        spec = np.abs(np.fft.rfft(frame, 8 * win))
        f = np.fft.rfftfreq(8 * win, 1 / SR)
        band = (f >= lo) & (f <= hi)
        times.append(c)
        freqs.append(f[band][np.argmax(spec[band])])
    return np.array(times), np.array(freqs)


def hold_engine_speed(x, t0, t1, lo, hi, target_hz):
    """Resamples a rising pull so the engine stays at target_hz throughout.

    Engine sound scales with rpm as a whole, so stretching time by the ratio of
    the firing frequency to the target is exactly the change a steady engine
    speed would make.
    """
    times, freqs = firing_track(x, t0, t1, lo, hi)
    fit = np.polyfit(times, freqs, 2)
    src = t0 * SR
    out_pos = []
    while src < t1 * SR - 2:
        out_pos.append(src)
        # Read the source slower where its engine is faster than the target.
        src += target_hz / np.polyval(fit, src / SR)
    pos = np.array(out_pos)
    idx = np.arange(len(x))
    return np.stack([np.interp(pos, idx, x[:, c]) for c in range(x.shape[1])], axis=1), fit, times, freqs


def save(name, x, quality=5):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name + ".ogg")
    pcm = np.clip(x, -1, 1).astype(np.float32)
    cmd = ["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(SR), "-ac", str(pcm.shape[1]), "-i", "-",
           "-c:a", "libvorbis", "-q:a", str(quality), path]
    subprocess.run(cmd, input=pcm.tobytes(), check=True)
    print(f"  {name:22s} {len(x) / SR:6.2f} s  {pcm.shape[1]}ch  rms {rms_db(x):6.1f} dB  {os.path.getsize(path) / 1024:6.0f} KB")


def build():
    print("Engine")
    idle = load("engine/idling.mp3", mono=True)
    save("engine_idle", normalise(make_loop(cut(idle, 1.0, 9.0), 0.5), "rms", -18))

    accel = load("engine/accelleration.mp3", mono=True)
    held, fit, times, freqs = hold_engine_speed(accel, 9.0, 13.5, 80, 160, LOAD_FIRING_HZ)
    print(f"  load pull: firing {freqs.min():.0f}-{freqs.max():.0f} Hz held at {LOAD_FIRING_HZ:.0f} Hz")
    save("engine_load", normalise(make_loop(held, 0.6), "rms", -18))

    start = load("engine/enginestart.mp3", mono=True)
    save("engine_start", normalise(fade(cut(start, 0.0, 3.2), 0.0, 1.2), "peak", -1))
    stop = load("engine/enginestop.mp3", mono=True)
    save("engine_stop", normalise(fade(cut(stop, 3.8), 0.3, 0.4), "peak", -1))
    save("air_brake", normalise(fade(load("engine/airbrakes.mp3", mono=True), 0.0, 0.3), "peak", -1))

    print("Bus")
    save("door_open", normalise(fade(cut(load("bus/bus-doors-open-automatically.mp3", mono=True), 0.5, 3.4), 0.15, 0.4), "peak", -1))
    save("door_close", normalise(fade(cut(load("bus/bus-doors-close-automatically.mp3", mono=True), 0.3, 5.6), 0.15, 0.4), "peak", -1))
    save("door_hydraulic", normalise(fade(load("bus/mixkit-hydraulic-bus-door-2709.wav", mono=True), 0.0, 0.2), "peak", -1))

    indicator = load("bus/car-indicator.mp3", mono=True)
    clicks = onsets(indicator)
    # Steady part of the take: clicks 3 and 4 are a relay's on and off clicks.
    tick, tock = clicks[3], clicks[4]
    save("indicator_tick", normalise(fade(cut(indicator, tick - 0.004, tick + 0.12), 0.002, 0.03), "peak", -3))
    save("indicator_tock", normalise(fade(cut(indicator, tock - 0.004, tock + 0.12), 0.002, 0.03), "peak", -3))

    beeper = load("bus/reverse-beeper.mp3", mono=True)
    beeps = np.array(onsets(beeper))
    period = np.polyfit(np.arange(len(beeps)), beeps, 1)[0]
    first = beeps[1] - 0.01
    print(f"  reverse beeper period {period:.4f} s")
    save("reverse_beeper", normalise(cut(beeper, first, first + 8 * period), "peak", -1))

    horn = load("bus/universfield-car-horn.mp3", mono=True)
    save("horn_bus", normalise(fade(cut(horn, 0.05, 1.35), 0.005, 0.15), "peak", -1))
    save("horn_car_tap", normalise(fade(load("horn/mixkit-classic-car-horn-1565.wav", mono=True), 0.0, 0.05), "peak", -1))
    save("horn_car_blast", normalise(fade(load("bus/double-car-honk.mp3", mono=True), 0.0, 0.08), "peak", -1))

    save("cabin_passengers", normalise(make_loop(cut(load("bus/mixkit-bus-interior-ambience-with-people-2707.wav"), 0.0, 17.0), 1.5), "rms", -20))
    save("station_ambience", normalise(fade(cut(load("bus/mixkit-bus-departure-zone-2710.wav"), 0.8, 8.7), 0.6, 1.5), "rms", -20))
    # The bus is loudest 3.5-5 s in; SoundLibrary.PassByPeakSeconds matches the cut.
    save("heavy_vehicle_pass", normalise(fade(cut(load("bus/mixkit-city-traffic-bus-pass-by-3031.wav", mono=True), 0.0, 9.0), 0.2, 2.0), "peak", -1))

    print("World")
    save("city_traffic", normalise(make_loop(cut(load("environmentnoises/mixkit-urban-city-sounds-and-light-car-traffic-369.wav"), 0.5, 23.5), 2.0), "rms", -20, soft=True))
    save("street_people", normalise(make_loop(cut(load("environmentnoises/mixkit-street-ambience-with-walking-people-375.wav"), 0.0, 46.0), 2.5), "rms", -22, soft=True), quality=4)
    save("night_insects", normalise(make_loop(cut(load("environmentnoises/mixkit-crickets-and-insects-in-the-wild-ambience-39.wav"), 0.0, 25.5), 2.0), "rms", -24, soft=True))
    save("dog_bark", normalise(load("environmentnoises/mixkit-dog-barking-twice-1.wav", mono=True), "peak", -1))
    save("passenger_sneeze", normalise(fade(load("passangers/mixkit-sick-man-sneeze-2213.wav", mono=True), 0.0, 0.1), "peak", -1))

    print("Rain and thunder")
    save("rain_light", normalise(make_loop(load("rain/mixkit-light-rain-loop-2393.wav"), 1.5), "rms", -22, soft=True))
    save("rain_medium", normalise(make_loop(cut(load("rain/calming-rain.mp3"), 4.0, 64.0), 2.5), "rms", -20, soft=True), quality=4)
    save("rain_heavy", normalise(make_loop(load("rain/mixkit-heavy-rain-drops-2399.wav"), 1.5), "rms", -18, soft=True))
    save("thunder_near", normalise(fade(load("rain/thunder-clap.mp3"), 0.0, 0.8), "peak", -1))
    rumble = load("rain/mixkit-thunder-rumble-during-a-storm-2395.wav")
    save("thunder_far_1", normalise(fade(cut(rumble, 0.2, 10.0), 0.3, 2.5), "peak", -2))
    save("thunder_far_2", normalise(fade(cut(rumble, 31.0, 40.0), 0.3, 2.5), "rms", -24, soft=True))
    save("thunder_far_3", normalise(fade(cut(load("rain/mixkit-rain-and-thunder-storm-2390.wav"), 1.2, 15.0), 0.2, 3.0), "peak", -2))


if __name__ == "__main__":
    if not os.path.isdir(ROOT):
        sys.exit("Run from the project root: " + ROOT + " not found")
    build()
