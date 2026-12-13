"""Synthesizes the app demo's UI sounds (Assets/AppSounds/Ui): our own, so they can ship with the repository.

    python3 make-sounds.py            writes the WAV files; with ffmpeg on PATH also success.ogg
"""
import math
import os
import struct
import subprocess
import wave

RATE = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "Assets", "AppSounds", "Ui")


def tone(freqs, seconds, attack=0.004, decay=None, gain=0.45, noise=0.0):
    """A sum of sines whose pitch glides from freqs[0] to freqs[-1], with an exponential tail."""
    n = int(RATE * seconds)
    decay = decay or seconds / 4
    out, phase, seed = [], 0.0, 12345
    for i in range(n):
        t = i / RATE
        f = freqs[0] + (freqs[-1] - freqs[0]) * (i / n)
        phase += 2 * math.pi * f / RATE
        env = min(1.0, t / attack) * math.exp(-t / decay)
        v = math.sin(phase) + 0.3 * math.sin(2 * phase)
        if noise:
            seed = (seed * 1103515245 + 12345) & 0x7FFFFFFF
            v += noise * (seed / 0x3FFFFFFF - 1.0)
        out.append(v * env * gain)
    return out


def concat(*parts, gap=0.0):
    silence = [0.0] * int(RATE * gap)
    out = []
    for p in parts:
        out += p + silence
    return out


def write(name, samples):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(b"".join(struct.pack("<h", int(max(-1, min(1, s)) * 32767)) for s in samples))
    return path


write("tap.wav", tone([1800, 1500], 0.045, decay=0.012, noise=0.15))
write("open.wav", tone([520, 880], 0.14, decay=0.06))
write("close.wav", tone([880, 520], 0.12, decay=0.05))
write("error.wav", concat(tone([300, 280], 0.12, decay=0.08), tone([240, 220], 0.16, decay=0.1), gap=0.03))
success = write("success.wav", concat(tone([660], 0.09, decay=0.06), tone([880], 0.09, decay=0.06), tone([1320], 0.22, decay=0.12)))
try:
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", success, "-c:a", "libvorbis", "-q:a", "4",
                    os.path.join(OUT, "success.ogg")], check=True)
    os.remove(success)
except (OSError, subprocess.CalledProcessError):
    print("no ffmpeg: success stays a WAV")
