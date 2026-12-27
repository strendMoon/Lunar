using System.Collections.Generic; // Queue/List.
using UnityEngine; // MonoBehaviour, AudioSource, Microphone, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// v1.07: компактный аудиокодек VoIP-голоса для Radmin VPN: 16 кГц, моно, 40 мс чанки (640 сэмплов),
    /// сжатие G.711 μ-law (8 бит/сэмпл вместо 32 бит float) — 640 байт на пакет / ~16 КБ/с на говорящего (в 4 раза меньше трафика).
    /// </summary>
    public static class CoopVoiceCodec
    {
        public const int SampleRate = 16000; // Частота дискретизации голоса (16 кГц, моно).
        public const int ChunkSamples = 640; // 40 мс на пакет (25 пакетов/с).
        public const int MaxPacketBytes = 4096; // Защита от слишком больших входящих пакетов.

        // RMS-уровень чанка (0..1) для порога отсечения фоновой тишины (VAD).
        public static float Rms(float[] samples, int count)
        {
            if (samples == null || count <= 0) return 0f; // Нет данных.
            int n = Mathf.Min(count, samples.Length); if (n <= 0) return 0f; // Границы.
            double sum = 0.0; // Сумма квадратов.
            for (int i = 0; i < n; i++) { float v = samples[i]; sum += v * v; } // Копим.
            return Mathf.Sqrt((float)(sum / n)); // Среднеквадратичное значение.
        }

        // Кодирует моно float[-1..1] в μ-law байты (по одному байту на сэмпл).
        public static byte[] Encode(float[] samples, int count)
        {
            int n = samples == null ? 0 : Mathf.Min(Mathf.Max(0, count), samples.Length); // Сколько сэмплов.
            byte[] data = new byte[n]; // Результат.
            for (int i = 0; i < n; i++) data[i] = EncodeSample(samples[i]); // По сэмплам.
            return data;
        }

        // Декодирует μ-law байты обратно в моно float[-1..1].
        public static float[] Decode(byte[] data)
        {
            if (data == null || data.Length == 0) return new float[0]; // Пусто.
            int n = Mathf.Min(data.Length, MaxPacketBytes); // Защита от переполнения.
            float[] samples = new float[n]; // Результат.
            for (int i = 0; i < n; i++) samples[i] = DecodeSample(data[i]); // По байтам.
            return samples; // Готово.
        }

        // Один сэмпл float → G.711 μ-law (стандартная компрессия 8 бит).
        public static byte EncodeSample(float sample)
        {
            int pcm = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(sample, -1f, 1f) * 32767f), -32767, 32767); // 16-бит PCM.
            int sign = pcm < 0 ? 0x80 : 0x00; if (pcm < 0) pcm = -pcm; // Знак и модуль.
            if (pcm > 32635) pcm = 32635; // Клип.
            pcm += 0x84; // Bias μ-law.
            int exponent = 7; for (int expMask = 0x4000; (pcm & expMask) == 0 && exponent > 0; exponent--, expMask >>= 1) { } // Экспонента.
            int mantissa = (pcm >> (exponent + 3)) & 0x0F; // Мантисса.
            return (byte)(~(sign | (exponent << 4) | mantissa) & 0xFF); // Инвертированный код μ-law.
        }

        // Один байт G.711 μ-law → float[-1..1].
        public static float DecodeSample(byte muLaw)
        {
            int u = (~muLaw) & 0xFF; // Инверсия.
            int sign = u & 0x80, exponent = (u >> 4) & 0x07, mantissa = u & 0x0F; // Поля.
            int sample = ((mantissa << 3) + 0x84) << exponent; sample -= 0x84; // Декодирование.
            if (sign != 0) sample = -sample; // Знак.
            return Mathf.Clamp(sample / 32768f, -1f, 1f); // В float.
        }
    }

    /// <summary>
    /// Голосовой канал удалённого игрока (v1.07): 3D AudioSource (spatialBlend = 1) на объекте напарника, группа VoiceChat
    /// микшера MainAudioMixer, принимает сжатые μ-law пакеты и проигрывает поток. Источник привязан к сетевому префабу
    /// напарника и продолжает работать в режиме наблюдателя после его/вашей смерти (связь не рвётся до выхода из сессии).
    /// </summary>
    public class CoopVoiceChat : MonoBehaviour
    {
        public AudioSource Source { get; private set; } // Источник голоса (3D, группа VoiceChat).
        Queue<float[]> _queue = new Queue<float[]>(); // Очередь декодированных PCM-чанков.
        AudioClip _clip; int _sampleRate = CoopVoiceCodec.SampleRate; int _channels = 1; int _writePos; // Потоковый клип.
        public UnityEngine.Audio.AudioMixerGroup OutputGroup => Source != null ? Source.outputAudioMixerGroup : null; // Группа VoiceChat.
        public int ReceivedPackets { get; private set; } // Принято голосовых пакетов (для тестов/отладки).
        public int ReceivedBytes { get; private set; } // Принято байт сжатого голоса.
        public float LastPacketRms { get; private set; } // RMS последнего принятого пакета.
        public static float LastAnyPacketRealtime { get; private set; } = -100f; // Время последнего принятого голоса (любой напарник).
        public static bool AnyRemoteSpeaking => Time.unscaledTime - LastAnyPacketRealtime < 0.5f; // Кто-то из напарников сейчас говорит.

        public void InitializeRemote()
        {
            Source = gameObject.AddComponent<AudioSource>(); // Источник.
            Source.playOnAwake = false; Source.loop = true; Source.spatialBlend = 1f; Source.dopplerLevel = 0f; Source.volume = 1f; // 3D-голос от персонажа напарника.
            Source.rolloffMode = AudioRolloffMode.Logarithmic; Source.minDistance = 2f; Source.maxDistance = 40f; Source.spread = 25f; // Слышно рядом и на расстоянии, тише вдали.
            AudioManager.ApplyVoiceChatSource(Source); // Группа VoiceChat в MainAudioMixer (громкость «Голос голоса (напарников)» / ползунок VoiceChat).
        }

        // Принимает сжатый μ-law пакет от напарника (вызывается сетевым слоем RPC).
        public void PushPcm(byte[] encoded, int sampleRate = CoopVoiceCodec.SampleRate)
        {
            if (encoded == null || encoded.Length == 0 || encoded.Length > CoopVoiceCodec.MaxPacketBytes) return; // Пусто/слишком большой пакет.
            float[] samples = CoopVoiceCodec.Decode(encoded); // Декодируем μ-law → float.
            if (samples.Length == 0) return; // Нет данных.
            _sampleRate = Mathf.Clamp(sampleRate, 8000, 24000); _channels = 1; // Формат (16 кГц моно).
            _queue.Enqueue(samples); // В очередь воспроизведения.
            ReceivedPackets++; ReceivedBytes += encoded.Length; LastPacketRms = CoopVoiceCodec.Rms(samples, samples.Length); LastAnyPacketRealtime = Time.unscaledTime; // Статистика/индикатор «кто-то говорит».
        }

        // Совместимость: приём несжатых float PCM-чанков (например, из тестов/старых вызовов).
        public void PushPcm(float[] samples, int sampleRate = CoopVoiceCodec.SampleRate)
        {
            if (samples == null || samples.Length == 0) return; // Пусто.
            _sampleRate = Mathf.Clamp(sampleRate, 8000, 24000); _channels = 1; // Формат.
            _queue.Enqueue(samples); // В очередь.
            ReceivedPackets++; ReceivedBytes += samples.Length * 2; LastPacketRms = CoopVoiceCodec.Rms(samples, samples.Length); LastAnyPacketRealtime = Time.unscaledTime; // Статистика.
        }

        // Очистка при выходе игрока из сети/смене сцены.
        public void Clear()
        {
            _queue.Clear(); _clip = null; _writePos = 0; // Сброс буфера.
            if (Source != null) { Source.Stop(); Source.clip = null; } // Тишина.
        }

        void OnDestroy() { if (Source != null) Source.Stop(); } // Освобождаем источник.

        void Update()
        {
            if (Source == null) return; // Нет источника.
            if (_queue.Count == 0) return; // Нет новых данных (уже проигрываемый клип продолжает звучать).
            if (_clip == null) // Создаём потоковый клип при первом пакете (2 секунды кольцевого буфера).
            {
                _clip = AudioClip.Create("CoopVoiceStream", _sampleRate * 2, _channels, _sampleRate, false); // 2 секунды буфера.
                Source.clip = _clip; _writePos = 0; // Назначаем.
            }
            while (_queue.Count > 0) // Заполняем буфер.
            {
                float[] data = _queue.Peek(); int clipSamples = _clip.samples; // Данные/размер.
                if (data.Length > clipSamples) { _queue.Dequeue(); continue; } // Аномально длинный чанк — пропускаем.
                if (_writePos + data.Length > clipSamples) _writePos = 0; // Кольцевой буфер.
                _clip.SetData(data, _writePos); _writePos += data.Length; _queue.Dequeue(); // Пишем и снимаем.
            }
            if (!Source.isPlaying) Source.Play(); // Запускаем воспроизведение.
        }
    }

    /// <summary>
    /// Локальный захват микрофона для кооп-голосового чата (v1.07):
    ///  • работает СТРОГО в мультиплеерной сессии (CoopNetwork.IsCoopActive — хост или клиент); в одиночной игре
    ///    микрофон не захватывается (Initialize/Update сразу выходят, Microphone.Start не вызывается);
    ///  • 16 кГц моно, 40 мс чанки, усиление микрофона (MicGain 0–200%), сжатие μ-law (640 байт/пакет);
    ///  • Push-to-Talk (по умолчанию Вкл): передача только пока зажата назначенная клавиша/кнопка мыши;
    ///  • без PTT: постоянная передача с порогом отсечения фоновой тишины (VoiceActivationThreshold по RMS).
    /// </summary>
    public class CoopVoiceCapture : MonoBehaviour
    {
        public const int SampleRate = CoopVoiceCodec.SampleRate; // 16000 Гц.
        public const int ChunkSamples = CoopVoiceCodec.ChunkSamples; // 640 сэмплов = 40 мс.
        AudioClip _clip; int _lastPos; readonly List<float> _pending = new List<float>(); float[] _temp = new float[SampleRate]; float[] _chunk = new float[ChunkSamples]; // Буферы.
        bool _micStarted; // Был ли запуск Microphone.Start (для корректного Microphone.End).
        public static CoopVoiceCapture Local { get; private set; } // Текущий локальный захват (для HUD-иконки/тестов).
        public bool Active { get; private set; } // Захватывается ли микрофон сейчас (только в кооп-сессии).
        public bool IsTransmitting { get; private set; } // Передаётся ли голос в данный момент (HUD-иконка).
        public bool PttHeld { get; private set; } // Зажата ли клавиша PTT сейчас.
        public int TransmittedChunks { get; private set; } // Сколько голосовых пакетов отправлено.
        public int ProcessedChunks { get; private set; } // Сколько чанков обработано (для тестов/отладки).
        public float LastRms { get; private set; } // RMS последнего обработанного чанка (после усиления).
        public byte[] LastEncodedPacket { get; private set; } // Последний сжатый μ-law пакет (640 байт).
        public int SampleRateHz => SampleRate; // 16000 Гц.
        public int ChunkSize => ChunkSamples; // 640 сэмплов (40 мс).
        public bool CoopOnly => CoopNetwork.IsCoopActive; // Разрешён ли захват (только активная кооп-сессия).
        public bool MicrophoneStarted => _micStarted; // Вызывался ли Microphone.Start.

        // Инициализация: в одиночной игре микрофон НЕ запускается; в кооп-сессии (хост/клиент) — запускаем захват.
        public void Initialize()
        {
            Local = this; _pending.Clear(); IsTransmitting = false; PttHeld = false; // Сброс.
            if (!CoopNetwork.IsCoopActive) { Active = false; return; } // Строго только мультиплеер: в одиночной игре микрофон не трогаем.
            TryStartMicrophone(); // Запуск микрофона (если есть устройство).
        }

        void TryStartMicrophone()
        {
            if (Active || _micStarted) return; // Уже запущен/пытались.
            if (!CoopNetwork.IsCoopActive) return; // Строгая привязка к кооп-сессии.
            try // Микрофон может отсутствовать/быть запрещён — не ломаем игру.
            {
                string[] devices = Microphone.devices; // Список устройств.
                if (devices == null || devices.Length == 0) return; // Нет микрофона.
                _clip = Microphone.Start(null, true, 1, SampleRate); // 1-секундный кольцевой буфер 16 кГц моно.
                if (_clip == null) return; // Не удалось запустить.
                _micStarted = true; _lastPos = Mathf.Max(0, Microphone.GetPosition(null)); Active = true; // Готово.
                _pending.Clear(); // Чистый буфер.
            }
            catch { Active = false; _micStarted = false; _clip = null; } // При ошибке захват выключен.
        }

        void StopMicrophone()
        {
            try { if (_micStarted) Microphone.End(null); } catch { } // Освобождаем устройство.
            _micStarted = false; Active = false; _clip = null; _pending.Clear(); IsTransmitting = false; PttHeld = false; // Сброс.
        }

        // Полное завершение (выход из сети/уничтожение префаба).
        public void Shutdown() { StopMicrophone(); if (Local == this) Local = null; }

        void OnDisable() { StopMicrophone(); if (Local == this) Local = null; } // Освобождаем микрофон.
        void OnDestroy() { StopMicrophone(); if (Local == this) Local = null; }

        void Update()
        {
            if (!CoopNetwork.IsCoopActive) { if (Active || _micStarted || IsTransmitting) StopMicrophone(); IsTransmitting = false; return; } // Одиночная игра/сессия закрыта — микрофон не захватываем.
            if (!Active) { TryStartMicrophone(); if (!Active) { if (GameSettings.VoicePushToTalk && !GameSettings.VoiceKeyHeld()) IsTransmitting = false; return; } } // Ленивый запуск при наличии устройства.
            bool ptt = GameSettings.VoicePushToTalk; bool held = ptt && GameSettings.VoiceKeyHeld(); PttHeld = held; // PTT-клавиша/кнопка мыши.
            if (ptt && !held) IsTransmitting = false; // Клавиша отпущена — сразу гасим индикатор передачи (следующий чанк не отправится).
            try // Читаем новые сэмплы из кольцевого клипа микрофона.
            {
                int pos = Microphone.GetPosition(null); if (pos < 0 || pos == _lastPos) return; // Нет новых данных.
                int total = _clip.samples; int count = pos - _lastPos; if (count < 0) count += total; // Сколько сэмплов пришло.
                if (count <= 0 || count > _temp.Length) { _lastPos = pos; return; } // Аномалия — пропускаем.
                _clip.GetData(_temp, _lastPos); _lastPos = pos; // Читаем.
                for (int i = 0; i < count; i++) _pending.Add(_temp[i]); // Копим.
                ProcessPending(); // Режем на 40-мс чанки, усиливаем, проверяем PTT/VAD, сжимаем и отправляем.
            }
            catch { StopMicrophone(); } // При ошибке захвата отключаемся.
        }

        // v1.07: тестовый/внешний ввод сэмплов (идёт через тот же тракт: gain → PTT/VAD → μ-law → сеть). В одиночной игре не передаёт.
        public int ProcessSamples(float[] samples)
        {
            if (samples == null || samples.Length == 0) return 0; // Нет данных.
            if (!CoopNetwork.IsCoopActive) { IsTransmitting = false; return 0; } // Строго только мультиплеер.
            for (int i = 0; i < samples.Length; i++) _pending.Add(samples[i]); // В буфер.
            return ProcessPending(); // Обработка чанков.
        }

        int ProcessPending()
        {
            int chunks = 0; // Сколько чанков обработано.
            while (_pending.Count >= ChunkSamples) // По 40 мс.
            {
                _pending.CopyTo(0, _chunk, 0, ChunkSamples); _pending.RemoveRange(0, ChunkSamples); // Извлекаем чанк.
                ProcessChunk(_chunk); chunks++; // Обрабатываем.
            }
            return chunks;
        }

        void ProcessChunk(float[] chunk)
        {
            float gain = Mathf.Clamp(GameSettings.MicGain, 0f, 2f); // Усиление микрофона 0–200%.
            for (int i = 0; i < chunk.Length; i++) chunk[i] = Mathf.Clamp(chunk[i] * gain, -1f, 1f); // Усиливаем и ограничиваем.
            float rms = CoopVoiceCodec.Rms(chunk, chunk.Length); LastRms = rms; ProcessedChunks++; // RMS после усиления.
            bool ptt = GameSettings.VoicePushToTalk; bool held = ptt && GameSettings.VoiceKeyHeld(); PttHeld = held; // PTT-режим.
            bool transmit = ptt ? held : rms >= Mathf.Clamp(GameSettings.VoiceActivationThreshold, 0f, 1f); // PTT: только при зажатой клавише; VAD: выше порога тишины.
            IsTransmitting = transmit; // Состояние для HUD.
            if (!transmit) return; // Тишина/клавиша отпущена — пакет не отправляем.
            byte[] encoded = CoopVoiceCodec.Encode(chunk, chunk.Length); // Сжатие μ-law (640 байт вместо 2560 байт float).
            LastEncodedPacket = encoded; // Для тестов/отладки.
            CoopNetwork.SendVoiceChunk(encoded, SampleRate); // Хост → клиентам напрямую; клиент → серверу → остальным.
            TransmittedChunks++; // Счётчик отправленных пакетов.
        }
    }
}
