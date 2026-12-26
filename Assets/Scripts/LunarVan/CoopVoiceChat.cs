using System.Collections.Generic;
using UnityEngine;

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Голосовой канал удалённого игрока: AudioSource (3D) направлен в группу VoiceChat микшера MainAudioMixer, принимает PCM-поток.</summary>
    public class CoopVoiceChat : MonoBehaviour
    {
        public AudioSource Source { get; private set; } // Источник голоса.
        Queue<float[]> _queue = new Queue<float[]>(); // Очередь PCM-чанков.
        AudioClip _clip; int _sampleRate = 16000; int _channels = 1; int _writePos; // Потоковый клип.
        public UnityEngine.Audio.AudioMixerGroup OutputGroup => Source != null ? Source.outputAudioMixerGroup : null; // Группа VoiceChat.

        public void InitializeRemote()
        {
            Source = gameObject.AddComponent<AudioSource>(); // Источник.
            Source.playOnAwake = false; Source.loop = true; Source.spatialBlend = 1f; Source.dopplerLevel = 0f; Source.volume = 1f; Source.minDistance = 2f; Source.maxDistance = 40f; // 3D-голос.
            AudioManager.ApplyVoiceChatSource(Source); // Группа VoiceChat в MainAudioMixer.
        }

        // Добавляет входящий PCM-поток удалённого игрока (моно float 16 кГц) в очередь воспроизведения.
        public void PushPcm(float[] samples, int sampleRate = 16000)
        {
            if (samples == null || samples.Length == 0) return; // Пусто.
            _sampleRate = Mathf.Clamp(sampleRate, 8000, 48000); _channels = 1; // Формат.
            _queue.Enqueue(samples); // В очередь.
        }

        void Update()
        {
            if (Source == null || _queue.Count == 0) return; // Нет данных/источника.
            if (_clip == null) // Создаём потоковый клип при первом пакете.
            {
                _clip = AudioClip.Create("CoopVoiceStream", _sampleRate * 2, _channels, _sampleRate, false); // 2 секунды буфера.
                Source.clip = _clip; _writePos = 0; // Назначаем.
            }
            while (_queue.Count > 0) // Заполняем буфер.
            {
                float[] data = _queue.Peek(); int clipSamples = _clip.samples; // Данные/размер.
                if (_writePos + data.Length > clipSamples) _writePos = 0; // Кольцевой буфер.
                _clip.SetData(data, _writePos); _writePos += data.Length; _queue.Dequeue(); // Пишем и снимаем.
            }
            if (!Source.isPlaying) Source.Play(); // Запускаем воспроизведение.
        }
    }

    /// <summary>
    /// Локальный захват микрофона для кооп-голосового чата (v0.32): PCM 16 кГц моно → сеть → удалённые CoopVoiceChat
    /// (AudioSource в группе VoiceChat). Если микрофона нет (headless/тесты/нет устройства) — тихо отключается.
    /// </summary>
    public class CoopVoiceCapture : MonoBehaviour
    {
        const int SampleRate = 16000; // Частота дискретизации голоса.
        const int ChunkSamples = 640; // 40 мс на пакет.
        AudioClip _clip; int _lastPos; readonly List<float> _pending = new List<float>(); float[] _temp = new float[4096]; // Буферы.
        public bool Active { get; private set; } // Идёт ли захват.
        public void Initialize()
        {
            try // Микрофон может отсутствовать/быть запрещён — не ломаем игру.
            {
                if (Microphone.devices == null || Microphone.devices.Length == 0) return; // Нет устройств.
                _clip = Microphone.Start(null, true, 1, SampleRate); if (_clip == null) return; // Старт.
                _lastPos = Microphone.GetPosition(null); Active = true; // Готово.
            }
            catch { Active = false; _clip = null; }
        }
        void OnDisable() { try { if (Active) Microphone.End(null); } catch { } Active = false; } // Освобождаем микрофон.
        void Update()
        {
            if (!Active || _clip == null) return; // Нет захвата.
            if (!CoopNetwork.IsCoopActive || CoopNetwork.World == null) return; // Только в кооп-игре.
            try // Читаем новые сэмплы из кольцевого клипа микрофона.
            {
                int pos = Microphone.GetPosition(null); if (pos < 0 || pos == _lastPos) return; // Нет новых данных.
                int total = _clip.samples; int count = pos - _lastPos; if (count < 0) count += total; // Сколько сэмплов пришло.
                if (count <= 0 || count > _temp.Length) { _lastPos = pos; return; } // Аномалия — пропускаем.
                _clip.GetData(_temp, _lastPos); _lastPos = pos; // Читаем.
                for (int i = 0; i < count; i++) _pending.Add(_temp[i]); // Копим.
                while (_pending.Count >= ChunkSamples) // По 40 мс.
                {
                    float[] chunk = new float[ChunkSamples]; _pending.CopyTo(0, chunk, 0, ChunkSamples); _pending.RemoveRange(0, ChunkSamples); // Чанк.
                    CoopNetwork.SendVoiceChunk(chunk, SampleRate); // Отправляем в сеть (хост → клиентам, клиент → хосту → остальным).
                }
            }
            catch { Active = false; } // При ошибке захвата отключаемся.
        }
    }
}
