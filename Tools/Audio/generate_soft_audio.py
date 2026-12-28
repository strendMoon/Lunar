#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""v1.40: мягкие естественные сэмплы шагов (реголит/металл/салон) и атмосферный звук урона от бури.
Чистый Python stdlib (wave/array/math/random), 16-bit PCM mono 44.1 kHz. Без резких щелчков:
плавная атака (нулевая производная на старте), мягкие НЧ/СЧ-составляющие, плавное затухание в ноль.
Запуск: python3 Tools/Audio/generate_soft_audio.py
"""
import array, math, os, random, wave

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
OUT = os.path.join(ROOT, 'Assets', 'Audio')
SR = 44100

def clamp(x, a, b): return a if x < a else (b if x > b else x)

def smooth_env(t, attack, decay):
    if t < 0: return 0.0
    if attack > 1e-6 and t < attack:
        a = 0.5 - 0.5 * math.cos(math.pi * t / attack)
    else:
        a = 1.0
    d = math.exp(-max(0.0, t - attack) / max(1e-4, decay))
    return a * d

def fade_edges(buf, fade_in=0.002, fade_out=0.02):
    n = len(buf); ni = min(n, int(fade_in * SR)); no = min(n, int(fade_out * SR))
    for i in range(ni):
        buf[i] *= 0.5 - 0.5 * math.cos(math.pi * i / max(1, ni))
    for i in range(no):
        buf[n - 1 - i] *= 0.5 - 0.5 * math.cos(math.pi * i / max(1, no))
    return buf

def normalize(buf, peak=1.0):
    m = max((abs(v) for v in buf), default=0.0)
    if m < 1e-9: return buf
    k = peak / m
    return [v * k for v in buf]

def tone(dur, f0, f1, attack, decay, phase0=0.0):
    n = int(dur * SR); out = []; ph = phase0
    for i in range(n):
        t = i / SR
        f = f0 + (f1 - f0) * (t / max(dur, 1e-5))
        e = smooth_env(t, attack, decay)
        ph += 2.0 * math.pi * f / SR
        out.append(math.sin(ph) * e)
    return fade_edges(out, 0.001, min(0.03, dur * 0.2))

def shaped_noise(dur, seed, cutoff, attack, decay, order=2, offset=0.0):
    n = int(dur * SR); out = []; rng = random.Random(seed)
    a = 1.0 - math.exp(-2.0 * math.pi * cutoff / SR)
    states = [0.0] * order
    for i in range(n):
        t = i / SR
        if t < offset:
            out.append(0.0); continue
        x = rng.uniform(-1.0, 1.0)
        s = x
        for k in range(order):
            states[k] += a * (s - states[k]); s = states[k]
        e = smooth_env(t - offset, attack, decay)
        out.append(s * e)
    return fade_edges(out, 0.001, min(0.03, dur * 0.2))

def mix_layers(layers, total_dur, peak):
    n = int(total_dur * SR); out = [0.0] * n
    for buf, w in layers:
        for i in range(min(n, len(buf))): out[i] += buf[i] * w
    return normalize(fade_edges(out, 0.003, min(0.04, total_dur * 0.2)), peak)

def write_wav(rel_path, samples, peak=None):
    path = os.path.join(OUT, rel_path); os.makedirs(os.path.dirname(path), exist_ok=True)
    if peak is not None: samples = normalize(samples, peak)
    pcm = array.array('h', [max(-32767, min(32767, int(round(v * 32767.0)))) for v in samples])
    with wave.open(path, 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(pcm.tobytes())
    print('[SoftAudio] %s dur=%.3fs samples=%d peak=%.3f' % (rel_path, len(samples) / SR, len(samples), max(abs(v) for v in samples)))

def regolith_step(i):
    pitch = [1.0, 1.06, 0.95, 1.03][i]; seed = 1100 + i * 131; dur = 0.27
    thump = tone(dur, 78 * pitch, 63 * pitch, 0.012, 0.072)
    body = tone(dur, 116 * pitch, 94 * pitch, 0.010, 0.036)
    crunch = shaped_noise(dur, seed, 620, 0.014, 0.060, 2)
    rumble = shaped_noise(dur, seed + 7, 145, 0.020, 0.090, 2)
    dust = shaped_noise(dur, seed + 13, 1250, 0.026, 0.050, 2)
    return mix_layers([(thump, 0.58), (body, 0.20), (crunch, 0.44), (rumble, 0.34), (dust, 0.075)], dur, 0.72)

def metal_step(i):
    pitch = [1.0, 1.045, 0.965, 1.02][i]; seed = 2200 + i * 127; dur = 0.23
    thump = tone(dur, 101 * pitch, 86 * pitch, 0.006, 0.046)
    res1 = tone(dur, 212 * pitch, 205 * pitch, 0.005, 0.050, 0.3)
    res2 = tone(dur, 318 * pitch, 308 * pitch, 0.005, 0.032, 1.1)
    res3 = tone(dur, 470 * pitch, 456 * pitch, 0.006, 0.020, 0.7)
    lowbody = shaped_noise(dur, seed, 250, 0.010, 0.055, 2)
    contact = shaped_noise(dur, seed + 11, 1200, 0.006, 0.028, 2)
    return mix_layers([(thump, 0.56), (res1, 0.17), (res2, 0.095), (res3, 0.035), (lowbody, 0.26), (contact, 0.22)], dur, 0.66)

def van_step(i):
    pitch = [1.0, 0.97, 1.03, 0.99][i]; seed = 3300 + i * 113; dur = 0.18
    thump = tone(dur, 86 * pitch, 72 * pitch, 0.011, 0.052)
    low = shaped_noise(dur, seed, 300, 0.013, 0.052, 2)
    body = shaped_noise(dur, seed + 5, 620, 0.017, 0.032, 2)
    res = tone(dur, 154 * pitch, 148 * pitch, 0.009, 0.040, 0.5)
    return mix_layers([(thump, 0.62), (low, 0.38), (body, 0.13), (res, 0.10)], dur, 0.60)

def storm_damage():
    dur = 0.95; n = int(dur * SR)
    # Глухой удар песка: мягкий низкочастотный шум + низкий толчок.
    sand = shaped_noise(dur, 7701, 150, 0.020, 0.24, 2)
    thud = tone(dur, 64, 44, 0.016, 0.20)
    # Треск скафандра: несколько коротких мягких зернистых вспышек среднечастотного шума (без резких ВЧ-щелчков).
    crackle = [0.0] * n
    for k, (off, amp, cut) in enumerate([(0.035, 0.70, 1000), (0.105, 0.45, 850), (0.175, 0.60, 1200), (0.265, 0.35, 750), (0.360, 0.28, 950)]):
        g = shaped_noise(0.12, 8100 + k * 37, cut, 0.004, 0.020, 2)
        s0 = int(off * SR)
        for j, v in enumerate(g):
            if s0 + j < n: crackle[s0 + j] += v * amp
    crackle = normalize(fade_edges(crackle, 0.002, 0.03), 1.0)
    # Предупреждающий импульс: два мягких низко-средних тона (не режут слух).
    pulse = [0.0] * n
    for k, off in enumerate([0.20, 0.46]):
        t1 = tone(0.20, 415, 360, 0.028, 0.075, 0.2 + k * 0.4)
        s0 = int(off * SR)
        for j, v in enumerate(t1):
            if s0 + j < n: pulse[s0 + j] += v * (0.85 if k == 0 else 0.65)
    pulse = normalize(fade_edges(pulse, 0.002, 0.03), 1.0)
    mix = mix_layers([(sand, 0.70), (thud, 0.52), (crackle, 0.16), (pulse, 0.36)], dur, 0.82)
    return mix

def main():
    for i in range(4):
        write_wav('Footsteps/Soft/regolith_soft_%d.wav' % i, regolith_step(i))
        write_wav('Footsteps/Soft/metal_soft_%d.wav' % i, metal_step(i))
        write_wav('Footsteps/Soft/van_soft_%d.wav' % i, van_step(i))
    # Фолбэк-одиночный шаг (совместимость Sfx.GetFootstepSingle) — мягкий шаг по реголиту.
    write_wav('Footsteps/Soft/step_char_soft.wav', regolith_step(0))
    write_wav('Vehicle/storm_damage.wav', storm_damage())
    print('[SoftAudio] done')

if __name__ == '__main__':
    main()
