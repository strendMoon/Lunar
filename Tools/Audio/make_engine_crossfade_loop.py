#!/usr/bin/env python3
"""v0.99: готовит бесшовный Crossfade Loop для основного звука двигателя броневика.

Исходник: любой 16-bit PCM WAV (~10 с) с хвостовой тишиной; путь передаётся аргументом (старый исходник удалён из проекта).
Что делает:
  1. Находит последний ненулевой сэмпл (отрезает хвостовую тишину и паузу на стыке).
  2. Делает equal-power кроссфейд длиной CROSSFADE_SEC: последние CROSSFADE_SEC секунды
     плавно подмешиваются в начало (cos/sin веса), длина петли = end - crossfade.
  3. Микширует стерео в моно (Unity 3D-источник spatialBlend=1 корректно позиционирует моно-клип)
     и сохраняет 16-bit PCM WAV.
На стыке петли нет щелчка/паузы: out[-1] = orig[end-1], out[0] = orig[end-crossfade],
это соседние сэмплы исходника, а зона кроссфейда плавно переводит хвост в начало.
Запуск: python3 Tools/Audio/make_engine_crossfade_loop.py <source.wav> <out.wav>
"""
import array
import math
import sys
import wave

CROSSFADE_SEC = 1.0  # Длина кроссфейда, с.
TARGET_RATE = 44100  # Частота дискретизации результата (как в исходнике).


def read_mono(path):
    with wave.open(path, 'rb') as w:
        ch, width, rate, frames = w.getnchannels(), w.getsampwidth(), w.getframerate(), w.getnframes()
        raw = w.readframes(frames)
    if width != 2:
        raise SystemExit('Ожидается 16-bit PCM WAV, получено width=%d' % width)
    if rate != TARGET_RATE:
        raise SystemExit('Ожидается %d Hz, получено %d' % (TARGET_RATE, rate))
    a = array.array('h')
    a.frombytes(raw)
    if ch == 1:
        return [v / 32768.0 for v in a]
    return [(a[i * ch] + a[i * ch + 1]) / 65536.0 for i in range(len(a) // ch)]


def last_non_silent(samples, threshold=1e-4):
    e = len(samples)
    while e > 0 and abs(samples[e - 1]) < threshold:
        e -= 1
    return e


def main(src, dst):
    mono = read_mono(src)
    end = last_non_silent(mono)
    if end < TARGET_RATE * 2:
        raise SystemExit('Слишком короткий файл')
    # Плавно обнуляем последние 5 мс (у исходника уже есть спад, но подстрахуемся).
    fade = int(0.005 * TARGET_RATE)
    for i in range(fade):
        mono[end - 1 - i] *= i / fade
    n = int(CROSSFADE_SEC * TARGET_RATE)
    length = end - n
    out = mono[:length]
    for i in range(n):
        t = i / (n - 1)
        w_in = math.sin(0.5 * math.pi * t)   # Начало исходника проявляется.
        w_out = math.cos(0.5 * math.pi * t)  # Хвост исходника затухает.
        out[i] = mono[i] * w_in + mono[length + i] * w_out
    peak = max(abs(v) for v in out)
    if peak > 0.999:
        scale = 0.999 / peak
        out = [v * scale for v in out]
    pcm = array.array('h', [max(-32768, min(32767, int(round(v * 32767.0)))) for v in out])
    with wave.open(dst, 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(TARGET_RATE)
        w.writeframes(pcm.tobytes())
    print('source=%s end=%.6fs crossfade=%.2fs loop=%.6fs peak=%.4f samples=%d -> %s' % (src, end / TARGET_RATE, CROSSFADE_SEC, length / TARGET_RATE, peak, length, dst))


if __name__ == '__main__':
    if len(sys.argv) != 3:
        raise SystemExit('Usage: make_engine_crossfade_loop.py <source.wav> <out.wav>')
    main(sys.argv[1], sys.argv[2])
