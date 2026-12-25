using UnityEngine; // AudioClip, Mathf.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>Процедурный синтез двух радиоволн: без внешних аудиофайлов и чужих лицензий.</summary>
    public static class RadioSynth
    {
        const int Rate = 22050; // Частота дискретизации: для эмбиента 22 кГц достаточно.

        // Округляет частоту так, чтобы за длину клипа укладывалось целое число периодов — тогда петля бесшовная.
        static float LoopFreq(float hz, float seconds)
        {
            float cycles = Mathf.Round(hz * seconds); // Ближайшее целое число периодов.
            return cycles / seconds; // Получаем чуть скорректированную частоту.
        }

        // «Тишина FM»: тёплый медленный аккорд с лёгким биением и «дыханием» громкости.
        public static AudioClip BuildTishinaFm()
        {
            float seconds = 12f; // Длина петли.
            int n = Mathf.RoundToInt(seconds * Rate); // Число сэмплов.
            float[] data = new float[n]; // Буфер.
            float[] freqs = { 110f, 164.81f, 220f, 277.18f, 329.63f, 440f }; // Ноты ля-минор/до-мажор для уютного аккорда.
            float[] amps = { 0.30f, 0.22f, 0.22f, 0.16f, 0.12f, 0.06f }; // Громкости нот.
            for (int i = 0; i < n; i++) // По сэмплам.
            {
                float t = (float)i / Rate; // Время в секундах.
                float s = 0f; // Сумма сигнала.
                for (int k = 0; k < freqs.Length; k++) // По нотам.
                {
                    float f = LoopFreq(freqs[k], seconds); // Бесшовная частота.
                    float vibrato = 1f + 0.0015f * Mathf.Sin(2f * Mathf.PI * (2f / seconds) * t + k); // Едва заметное «дыхание» высоты.
                    s += Mathf.Sin(2f * Mathf.PI * f * vibrato * t) * amps[k]; // Синус ноты.
                    s += Mathf.Sin(2f * Mathf.PI * f * 2f * t) * amps[k] * 0.12f; // Тихая вторая гармоника.
                }
                float swell = 0.72f + 0.18f * Mathf.Sin(2f * Mathf.PI * (1f / seconds) * t - 1.2f) + 0.08f * Mathf.Sin(2f * Mathf.PI * (3f / seconds) * t); // Медленное покачивание громкости.
                data[i] = s * swell * 0.42f; // Итоговая громкость с запасом.
            }
            AudioClip clip = AudioClip.Create("TishinaFM", n, 1, Rate, false); // Создаём клип.
            clip.SetData(data, 0); // Заполняем сэмплами.
            return clip; // Возвращаем.
        }

        // «Волна 666»: низкий гул, китовые песни (медленные скользящие синусы), сонарные щелчки и шум глубины.
        public static AudioClip BuildWave666()
        {
            float seconds = 14f; // Длина петли.
            int n = Mathf.RoundToInt(seconds * Rate); // Число сэмплов.
            float[] data = new float[n]; // Буфер.
            System.Random rng = new System.Random(666); // Детерминированный генератор для щелчков.
            float fSub = LoopFreq(42f, seconds); // Самый низкий гул (слышен на хороших колонках/наушниках).
            float fSub2 = LoopFreq(63f, seconds); // Вторая низкая нота.
            float fWhaleA = LoopFreq(175f, seconds); // Основной тон «кита».
            float fWhaleB = LoopFreq(262f, seconds); // Второй тон.
            for (int i = 0; i < n; i++) // По сэмплам.
            {
                float t = (float)i / Rate; // Время.
                float u = t / seconds; // Нормированное время 0..1.
                float sub = Mathf.Sin(2f * Mathf.PI * fSub * t) * 0.36f + Mathf.Sin(2f * Mathf.PI * fSub2 * t + 0.8f) * 0.18f; // Гул.
                sub *= 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * (2f / seconds) * t); // Медленное биение.
                // «Кит»: два плавных скольжения высоты за петлю (чтобы петля оставалась бесшовной, используем целые циклы фаз).
                float phaseA = 2f * Mathf.PI * fWhaleA * t + 2.2f * Mathf.Sin(2f * Mathf.PI * (2f / seconds) * t); // Модуляция фазы даёт вой.
                float phaseB = 2f * Mathf.PI * fWhaleB * t + 1.8f * Mathf.Sin(2f * Mathf.PI * (3f / seconds) * t + 1.1f); // Второй голос.
                float env = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * (1f / seconds) * t + 0.4f)), 2f); // «Вдох-выдох» кита раз в 14 секунд.
                float whale = (Mathf.Sin(phaseA) * 0.16f + Mathf.Sin(phaseB) * 0.09f) * env; // Песня кита.
                whale += Mathf.Sin(phaseA * 2.01f) * 0.025f * env; // Обертон.
                // Редкие сонарные щелчки и потрескивания давления.
                float click = 0f; // Щелчок в этом сэмпле.
                if (rng.NextDouble() < 0.00035) click = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.5f; // Короткий импульс.
                float noise = ((float)rng.NextDouble() * 2f - 1f) * 0.018f; // Тихий шум «давления».
                data[i] = (sub + whale + click + noise) * 0.72f; // Сводим и оставляем запас по амплитуде.
            }
            AudioClip clip = AudioClip.Create("Wave666", n, 1, Rate, false); // Создаём клип.
            clip.SetData(data, 0); // Заполняем.
            return clip; // Возвращаем.
        }
    }
}
