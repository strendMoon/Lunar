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
        public const float StopSilenceSeconds = 0.15f; // v1.60: если новые голосовые пакеты не приходят 0.15 с — источник останавливается и буфер обнуляется.
        public const int StreamBufferSeconds = 10; // v1.60: длина потокового клипа (запас под длинную фразу; loop=false).
        // v1.64: чистый живой голос без фильтров/эффектов. Базовое усиление входящего голоса 2x (диапазон 1.8–2.2) + мягкий лимитер
        // от перегруза; громкость ползунка 0–200% применяется программно к сэмплам (AudioSource.volume режется на 1.0).
        public const float VoiceGain = 2.0f; // Базовое усиление входящего голоса (1.8–2.2).
        public const float VoiceSpatialBlend = 1.0f; // Полностью 3D-голос (чисто и разборчиво рядом/в машине).
        public const float VoiceMinDistance = 8.0f; // В пределах 8 м — полная громкость.
        public const float VoiceMaxDistance = 45.0f; // Линейное затухание до 45 м.
        const float LimiterKnee = 0.85f; // Мягкий лимитер: до 0.85 — линейно (без искажений), выше — плавное насыщение.
        public AudioSource Source { get; private set; } // Источник голоса (3D, группа VoiceChat).
        Queue<float[]> _queue = new Queue<float[]>(); // Очередь декодированных PCM-чанков.
        AudioClip _clip; int _sampleRate = CoopVoiceCodec.SampleRate; int _writePos; // Потоковый клип и позиция записи.
        float[] _tailZeros; float[] _allZeros; float[] _scaled; float _lastPacketRealtime = -100f; // Тишина/таймер последнего пакета, буфер усиления.
        public UnityEngine.Audio.AudioMixerGroup OutputGroup => Source != null ? Source.outputAudioMixerGroup : null; // Группа VoiceChat.
        public int ReceivedPackets { get; private set; } // Принято голосовых пакетов (для тестов/отладки).
        public int ReceivedBytes { get; private set; } // Принято байт сжатого голоса.
        public float LastPacketRms { get; private set; } // RMS последнего принятого пакета.
        public static float LastAnyPacketRealtime { get; private set; } = -100f; // Время последнего принятого голоса (любой напарник).
        public static bool AnyRemoteSpeaking => Time.unscaledTime - LastAnyPacketRealtime < 0.5f; // Кто-то из напарников сейчас говорит.
        public bool IsPlaying => Source != null && Source.isPlaying; // Идёт ли воспроизведение сейчас.
        public bool HasBufferedAudio => _queue.Count > 0 || IsPlaying; // Есть ли активный/поставленный в очередь голос.
        public int BufferedChunks => _queue.Count; // Сколько чанков ещё в очереди.
        public int WritePosition => _writePos; // Позиция записи в потоковом клипе (для тестов).
        public float LastPacketRealtime => _lastPacketRealtime; // Время последнего пакета этого канала.
        public float UserVolume => Mathf.Clamp(GameSettings.VoiceVolume, 0f, 2f); // v1.64: значение ползунка «Голосовой чат» 0..2 (0–200%).
        public float EffectiveSampleGain => VoiceGain * UserVolume; // v1.64: программный множитель сэмплов (без учёта AudioSource.volume).
        public static float SoftLimit(float sample) { float a = Mathf.Abs(sample); if (a <= LimiterKnee) return sample; float over = (a - LimiterKnee) / (1f - LimiterKnee); float lim = LimiterKnee + (1f - LimiterKnee) * (float)System.Math.Tanh(over); return sample < 0f ? -lim : lim; } // Мягкий лимитер (не хрипит при усилении).

        public void InitializeRemote()
        {
            Source = gameObject.AddComponent<AudioSource>(); // Источник.
            StripVoiceFilters(); // v1.64: удаляем любые аудио-фильтры (HighPass/LowPass/Distortion/Reverb/Echo/Chorus) с объекта голоса.
            Source.playOnAwake = false; Source.loop = false; Source.spatialBlend = VoiceSpatialBlend; Source.dopplerLevel = 0f; Source.volume = 1f; // v1.60: loop=false — хвост буфера больше не зацикливается.
            Source.rolloffMode = AudioRolloffMode.Linear; Source.minDistance = VoiceMinDistance; Source.maxDistance = VoiceMaxDistance; Source.spread = 0f; // v1.64: 8 м полная громкость → 45 м линейно.
            Source.reverbZoneMix = 0f; Source.spatialize = false; Source.priority = 0; Source.bypassEffects = true; Source.bypassListenerEffects = true; Source.bypassReverbZones = true; // Чистый сухой голос без реверб/эффектов слушателя.
            AudioManager.ApplyVoiceChatSource(Source); // Группа VoiceChat в MainAudioMixer (нейтральная) + текущая громкость ползунка.
            SetPlaybackVolume(GameSettings.VoiceVolume); // v1.64: Source.volume = clamp01(voiceVolume), программное усиление читается при записи сэмплов.
        }

        // v1.64: удаляет с AudioSource/объекта голоса все аудио-фильтры — голос идёт абсолютно чисто, без DSP/помех/компрессии.
        void StripVoiceFilters()
        {
            AudioHighPassFilter[] hp = gameObject.GetComponentsInChildren<AudioHighPassFilter>(true); for (int i = 0; i < hp.Length; i++) if (hp[i] != null) Destroy(hp[i]);
            AudioLowPassFilter[] lp = gameObject.GetComponentsInChildren<AudioLowPassFilter>(true); for (int i = 0; i < lp.Length; i++) if (lp[i] != null) Destroy(lp[i]);
            AudioDistortionFilter[] df = gameObject.GetComponentsInChildren<AudioDistortionFilter>(true); for (int i = 0; i < df.Length; i++) if (df[i] != null) Destroy(df[i]);
            AudioReverbFilter[] rf = gameObject.GetComponentsInChildren<AudioReverbFilter>(true); for (int i = 0; i < rf.Length; i++) if (rf[i] != null) Destroy(rf[i]);
            AudioEchoFilter[] ef = gameObject.GetComponentsInChildren<AudioEchoFilter>(true); for (int i = 0; i < ef.Length; i++) if (ef[i] != null) Destroy(ef[i]);
            AudioChorusFilter[] cf = gameObject.GetComponentsInChildren<AudioChorusFilter>(true); for (int i = 0; i < cf.Length; i++) if (cf[i] != null) Destroy(cf[i]);
        }

        // v1.64: громкость голоса 0..2 → AudioSource.volume (0..1) + программный множитель к сэмплам (в Update при записи буфера).
        public void SetPlaybackVolume(float linear)
        {
            float v = Mathf.Clamp(linear, 0f, 2f);
            if (Source != null) Source.volume = Mathf.Clamp01(v); // AudioSource.volume в Unity ограничен 1.0 — остальное даёт программное усиление.
        }

        // Принимает сжатый μ-law пакет от напарника (вызывается сетевым слоем RPC).
        public void PushPcm(byte[] encoded, int sampleRate = CoopVoiceCodec.SampleRate)
        {
            if (encoded == null || encoded.Length == 0 || encoded.Length > CoopVoiceCodec.MaxPacketBytes) return; // Пусто/слишком большой пакет.
            float[] samples = CoopVoiceCodec.Decode(encoded); // Декодируем μ-law → float.
            if (samples.Length == 0) return; // Нет данных.
            _sampleRate = Mathf.Clamp(sampleRate, 8000, 24000); // Формат (16 кГц моно).
            _queue.Enqueue(samples); // В очередь воспроизведения.
            ReceivedPackets++; ReceivedBytes += encoded.Length; LastPacketRms = CoopVoiceCodec.Rms(samples, samples.Length); // Статистика/индикатор «кто-то говорит».
            _lastPacketRealtime = Time.unscaledTime; LastAnyPacketRealtime = Time.unscaledTime; // Отметка приёма для авто-стопа через 0.15 с.
        }

        // Совместимость: приём несжатых float PCM-чанков (например, из тестов/старых вызовов).
        public void PushPcm(float[] samples, int sampleRate = CoopVoiceCodec.SampleRate)
        {
            if (samples == null || samples.Length == 0) return; // Пусто.
            _sampleRate = Mathf.Clamp(sampleRate, 8000, 24000); // Формат.
            _queue.Enqueue(samples); // В очередь.
            ReceivedPackets++; ReceivedBytes += samples.Length * 2; LastPacketRms = CoopVoiceCodec.Rms(samples, samples.Length); // Статистика.
            _lastPacketRealtime = Time.unscaledTime; LastAnyPacketRealtime = Time.unscaledTime; // Отметка приёма.
        }

        // v1.60: сигнал конца фразы от говорящего (StopTalking) — моментально обнуляет буфер и гасит источник.
        public void StopTalking() { FlushAndStop(); }

        // v1.60: полная очистка буфера воспроизведения (хвост заполняется нулями) и остановка источника.
        void FlushAndStop()
        {
            _queue.Clear(); // Очередь чанков.
            _writePos = 0; // С начала клипа для следующей фразы.
            if (_clip != null && _allZeros != null) _clip.SetData(_allZeros, 0); // Весь клип — чистая тишина (нет зацикленных последних слов).
            if (Source != null) { Source.Stop(); Source.timeSamples = 0; } // Источник остановлен.
        }

        // Очистка при выходе игрока из сети/смене сцены.
        public void Clear()
        {
            FlushAndStop(); // Очередь/буфер/источник.
            _clip = null; _tailZeros = null; _allZeros = null; // Освобождаем клип.
            if (Source != null) { Source.Stop(); Source.clip = null; } // Тишина.
        }

        void OnDestroy() { if (Source != null) Source.Stop(); } // Освобождаем источник.

        void Update()
        {
            if (Source == null) return; // Нет источника.
            // v1.64: синхронизируем AudioSource.volume с ползунком в реальном времени (в т.ч. для уже играющих источников).
            float userVol = Mathf.Clamp(GameSettings.VoiceVolume, 0f, 2f); float srcVol = Mathf.Clamp01(userVol);
            if (Mathf.Abs(Source.volume - srcVol) > 0.0001f) Source.volume = srcVol;
            // v1.60: если новые пакеты не приходят 0.15 с — принудительно останавливаем источник и обнуляем буфер (никакого зацикливания хвоста).
            if (Time.unscaledTime - _lastPacketRealtime > StopSilenceSeconds)
            {
                if (Source.isPlaying || _queue.Count > 0 || _writePos > 0) FlushAndStop(); // Хвост буфера — в тишину.
                return; // Нет новых данных.
            }
            if (_queue.Count == 0) return; // Нет новых данных, но таймер ещё не истёк (звучит только что записанное).
            if (_clip == null) // Создаём потоковый клип при первом пакете (10 секунд буфера, loop=false).
            {
                _clip = AudioClip.Create("CoopVoiceStream", _sampleRate * StreamBufferSeconds, 1, _sampleRate, false); // Потоковый клип.
                _allZeros = new float[_clip.samples]; // Полная тишина для сброса.
                _tailZeros = new float[Mathf.CeilToInt(StopSilenceSeconds * _sampleRate) + 8]; // Короткий хвост нулей после каждого чанка.
                Source.clip = _clip; Source.loop = false; _writePos = 0; // Назначаем.
            }
            int clipSamples = _clip.samples; // Размер буфера.
            if (!Source.isPlaying) _writePos = 0; // Новая фраза начинается с начала клипа (после FlushAndStop буфер уже в нулях).
            while (_queue.Count > 0) // Заполняем буфер.
            {
                float[] data = _queue.Peek(); // Очередной чанк.
                if (data.Length > clipSamples) { _queue.Dequeue(); continue; } // Аномально длинный чанк — пропускаем.
                if (_writePos + data.Length > clipSamples) // Переполнение буфера (очень длинная фраза > 10 с): начинаем клип заново без зацикливания.
                {
                    _queue.Clear(); _writePos = 0; if (Source.isPlaying) Source.Stop(); _clip.SetData(_allZeros, 0); Source.timeSamples = 0; // Чистый старт.
                }
                // v1.64: программное усиление сэмплов: VoiceGain (2x) × громкость ползунка (0..2) + мягкий лимитер (без хрипа/клиппинга).
                if (_scaled == null || _scaled.Length != data.Length) _scaled = new float[data.Length];
                float sampleGain = VoiceGain * userVol;
                for (int si = 0; si < data.Length; si++) _scaled[si] = SoftLimit(data[si] * sampleGain);
                _clip.SetData(_scaled, _writePos); // Пишем усиленный чанк.
                int tail = Mathf.Min(_tailZeros.Length, clipSamples - (_writePos + data.Length)); // Хвост после чанка.
                if (tail > 0) _clip.SetData(_tailZeros, _writePos + data.Length); // v1.60: хвост буфера сразу после данных — нули (тишина), а не старые сэмплы.
                _writePos += data.Length; _queue.Dequeue(); // Сдвигаем позицию и снимаем чанк.
            }
            if (!Source.isPlaying) { Source.clip = _clip; Source.loop = false; Source.timeSamples = 0; Source.Play(); } // Запускаем воспроизведение с начала фразы.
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
        string _activeMicDevice = ""; // v1.60: имя устройства, с которым реально запущен Microphone.Start ("" — системное по умолчанию/null).
        float _lastMicStartAttempt = -10f; // v1.67: троттлинг повторных попыток запуска/логов (не чаще 1 раза в секунду).
        bool _phraseActive; // v1.60: была ли отправлена хотя бы одна фраза, для которой нужен пакет конца фразы (StopTalking).
        public static CoopVoiceCapture Local { get; private set; } // Текущий локальный захват (для HUD-иконки/тестов).
        public string ActiveMicrophone => _activeMicDevice; // v1.60: активное устройство записи (для настроек/тестов).
        public bool PhraseActive => _phraseActive; // v1.60: идёт ли сейчас передаваемая фраза (для тестов).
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
            Local = this; _pending.Clear(); IsTransmitting = false; PttHeld = false; _phraseActive = false; // Сброс.
            if (!CoopNetwork.IsCoopActive) { Active = false; return; } // Строго только мультиплеер: в одиночной игре микрофон не трогаем.
            TryStartMicrophone(); // Запуск микрофона (если есть устройство).
        }

        // v1.60: реальный список доступных микрофонов системы (без исключений в средах без аудиоустройств).
        public static string[] AvailableMicrophones()
        {
            try { string[] d = Microphone.devices; return d ?? new string[0]; } catch { return new string[0]; } // Список устройств или пусто.
        }
        // v1.60/v1.67: выбор устройства: сохранённое имя, если оно непустое и есть в текущем списке Microphone.devices,
        // иначе автоматически первый доступный микрофон системы (devices[0]); "" — устройств нет (тогда TryStart пробует null-устройство по умолчанию).
        public static string ResolveMicrophoneDevice()
        {
            string[] devices = AvailableMicrophones(); // Реальный список устройств.
            string saved = GameSettings.VoiceMicrophoneName ?? ""; // Сохранённый выбор (может быть пустым/устаревшим).
            if (devices.Length == 0) return ""; // Микрофонов нет — вызывающий код попробует Microphone.Start(null).
            if (!string.IsNullOrEmpty(saved) && System.Array.IndexOf(devices, saved) >= 0) return saved; // Сохранённое устройство реально доступно.
            return devices[0]; // Автовыбор первого доступного микрофона системы.
        }
        // v1.60: смена микрофона в настройках — немедленно остановить старую запись и запустить с новым устройством.
        public static void NotifyMicrophoneSettingChanged() { if (Local != null) Local.ReloadMicrophone(); }
        public void ReloadMicrophone()
        {
            SendStopIfActive(); // Сообщаем слушателям конец фразы на старом устройстве.
            StopMicrophone(); // Microphone.End(старое имя).
            _lastMicStartAttempt = -10f; // Новая попытка запуска без троттлинга.
            if (CoopNetwork.IsCoopActive) TryStartMicrophone(); // Запуск Microphone.Start(новое имя) в активной кооп-сессии.
        }

        void TryStartMicrophone()
        {
            if (Active || _micStarted) return; // Уже запущен/пытались.
            if (!CoopNetwork.IsCoopActive) return; // Строгая привязка к кооп-сессии.
            if (Time.unscaledTime - _lastMicStartAttempt < 1f) return; // v1.67: не спамим попытками/логами каждый кадр.
            _lastMicStartAttempt = Time.unscaledTime; // Отметка попытки.
            string[] devices = AvailableMicrophones(); // Актуальный список устройств системы.
            string saved = GameSettings.VoiceMicrophoneName ?? ""; // Что сохранено в настройках.
            string device = ResolveMicrophoneDevice(); // Сохранённое (если есть в списке) либо автоматически devices[0].
            bool savedValid = !string.IsNullOrEmpty(saved) && System.Array.IndexOf(devices, saved) >= 0; // Совпадает ли сохранённое имя текущему списку.
            Debug.Log($"[CoopVoice] Запуск микрофона: сохранённый='{saved}' (валиден={savedValid}), доступно устройств={devices.Length}, выбран='{(string.IsNullOrEmpty(device) ? "<системный по умолчанию/null>" : device)}'"); // v1.67: лог в консоль.
            try // Микрофон может отсутствовать/быть запрещён — не ломаем игру.
            {
                if (!string.IsNullOrEmpty(device)) _clip = Microphone.Start(device, true, 1, SampleRate); // 1-секундный кольцевой буфер 16 кГц моно с выбранным устройством.
                else _clip = Microphone.Start(null, true, 1, SampleRate); // v1.67: запасной вариант — системное устройство по умолчанию.
                if (_clip == null && !string.IsNullOrEmpty(device)) // Выбранное имя не запустилось — пробуем null (системный по умолчанию).
                {
                    Debug.LogWarning($"[CoopVoice] Microphone.Start('{device}') вернул null — пробуем системный микрофон по умолчанию (null)."); // Диагностика.
                    _clip = Microphone.Start(null, true, 1, SampleRate); device = null; // Запасной null.
                }
                if (_clip == null) { Debug.LogWarning("[CoopVoice] Не удалось запустить микрофон: Microphone.Start вернул null (проверьте разрешение на микрофон и устройство ввода)."); Active = false; _micStarted = false; _activeMicDevice = ""; return; } // Не удалось запустить — повторим позже.
                _activeMicDevice = device ?? ""; // Запоминаем реально запущенное устройство ("" — системный null) для GetPosition/End.
                _micStarted = true; _lastPos = Mathf.Max(0, Microphone.GetPosition(string.IsNullOrEmpty(_activeMicDevice) ? null : _activeMicDevice)); Active = true; _phraseActive = false; // Готово.
                _pending.Clear(); // Чистый буфер.
                Debug.Log($"[CoopVoice] Микрофон запущен: устройство='{(string.IsNullOrEmpty(_activeMicDevice) ? "<системный по умолчанию/null>" : _activeMicDevice)}', частота={SampleRate} Гц, канал=моно."); // v1.67: лог в консоль.
            }
            catch (System.Exception e) { Debug.LogWarning("[CoopVoice] Ошибка запуска микрофона: " + e.Message); Active = false; _micStarted = false; _clip = null; _activeMicDevice = ""; } // При ошибке захват выключен.
        }

        void StopMicrophone()
        {
            try { if (_micStarted) Microphone.End(string.IsNullOrEmpty(_activeMicDevice) ? null : _activeMicDevice); } catch { } // v1.60/v1.67: освобождаем запущенное устройство (null — системное по умолчанию).
            _micStarted = false; Active = false; _clip = null; _activeMicDevice = ""; _pending.Clear(); IsTransmitting = false; PttHeld = false; _phraseActive = false; // Сброс.
        }

        // v1.60: короткий сигнал конца фразы слушателям — мгновенно обнуляет их буфер воспроизведения (StopTalking).
        void SendStopIfActive()
        {
            if (!_phraseActive) return; // Фразы не было — не спамим.
            _phraseActive = false; // Один сигнал на фразу.
            CoopNetwork.SendVoiceStop(); // Хост → клиентам / клиент → серверу → остальным.
        }

        // Полное завершение (выход из сети/уничтожение префаба).
        public void Shutdown() { SendStopIfActive(); StopMicrophone(); if (Local == this) Local = null; }

        void OnDisable() { SendStopIfActive(); StopMicrophone(); if (Local == this) Local = null; } // Освобождаем микрофон и завершаем фразу.
        void OnDestroy() { SendStopIfActive(); StopMicrophone(); if (Local == this) Local = null; }

        void Update()
        {
            if (!CoopNetwork.IsCoopActive) { if (Active || _micStarted || IsTransmitting) StopMicrophone(); IsTransmitting = false; return; } // Одиночная игра/сессия закрыта — микрофон не захватываем.
            if (!Active) { TryStartMicrophone(); if (!Active) { if (GameSettings.VoicePushToTalk && !GameSettings.VoiceKeyHeld()) IsTransmitting = false; return; } } // Ленивый запуск при наличии устройства.
            bool ptt = GameSettings.VoicePushToTalk; bool held = ptt && GameSettings.VoiceKeyHeld(); PttHeld = held; // PTT-клавиша/кнопка мыши.
            if (ptt && !held) // Клавиша отпущена — сразу гасим индикатор и шлём пакет конца фразы слушателям.
            {
                IsTransmitting = false; SendStopIfActive(); _pending.Clear(); // v1.60: StopTalking + чистый буфер для следующей фразы.
            }
            try // Читаем новые сэмплы из кольцевого клипа микрофона.
            {
                if (_clip == null) return; // Нет клипа записи.
                string micDevice = string.IsNullOrEmpty(_activeMicDevice) ? null : _activeMicDevice; // "" — системный микрофон по умолчанию (null).
                int pos = Microphone.GetPosition(micDevice); if (pos < 0 || pos == _lastPos) return; // Нет новых данных (у выбранного устройства).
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
            if (!transmit) { SendStopIfActive(); return; } // v1.60: тишина/клавиша отпущена — короткий пакет конца фразы и тишина у слушателей.
            _phraseActive = true; // Начата/продолжается передаваемая фраза.
            byte[] encoded = CoopVoiceCodec.Encode(chunk, chunk.Length); // Сжатие μ-law (640 байт вместо 2560 байт float).
            LastEncodedPacket = encoded; // Для тестов/отладки.
            CoopNetwork.SendVoiceChunk(encoded, SampleRate); // Хост → клиентам напрямую; клиент → серверу → остальным.
            TransmittedChunks++; // Счётчик отправленных пакетов.
        }
    }
}
