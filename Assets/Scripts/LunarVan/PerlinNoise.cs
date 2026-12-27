using UnityEngine; // Mathf, Clamp01.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Детерминированный шум Перлина (2D, градиентный) для рельефа и процедурных текстур (Шаг 1 пересборки карты, v0.27):
    /// многооктавный FBM, ridged-многофрактал (скалистые гряды), тайлящийся вариант для бесшовных текстур слоёв Terrain.
    /// Не использует Mathf.PerlinNoise, чтобы не зависеть от его ограничений точности на больших координатах.
    /// </summary>
    public static class PerlinNoise
    {
        // 16 единичных градиентов по кругу (равномерное распределение направлений).
        static readonly float[] GradX = { 1f, 0.92388f, 0.70711f, 0.38268f, 0f, -0.38268f, -0.70711f, -0.92388f, -1f, -0.92388f, -0.70711f, -0.38268f, 0f, 0.38268f, 0.70711f, 0.92388f };
        static readonly float[] GradZ = { 0f, 0.38268f, 0.70711f, 0.92388f, 1f, 0.92388f, 0.70711f, 0.38268f, 0f, -0.38268f, -0.70711f, -0.92388f, -1f, -0.92388f, -0.70711f, -0.38268f };

        // Целочисленный хэш 32 бита: одинаковые входы дают одинаковый результат.
        static uint HashU(int x, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1274126177); // Смешиваем координаты и сид.
                h = (h ^ (h >> 13)) * 1274126177u; // Первый раунд перемешивания.
                h ^= h >> 16; // Второй раунд.
                return h; // Результат.
            }
        }

        // 0..1 из хэша (для крупинок/крапинок).
        public static float Hash01(int x, int z, int seed) => (HashU(x, z, seed) & 0x00FFFFFF) / 16777215f;

        // Квинтическая кривая сглаживания Перлина 6t^5 − 15t^4 + 10t^3.
        static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        // Градиентная точка в узле решётки.
        static float DotGrad(int ix, int iz, int seed, float dx, float dz)
        {
            int g = (int)(HashU(ix, iz, seed) & 15u); // Один из 16 градиентов.
            return GradX[g] * dx + GradZ[g] * dz; // Скалярное произведение.
        }

        // Классический 2D-шум Перлина, нормированный в 0..1 (0.5 — нейтраль).
        public static float Perlin01(float x, float z, int seed)
        {
            int ix = Mathf.FloorToInt(x), iz = Mathf.FloorToInt(z); // Левый нижний узел.
            float fx = x - ix, fz = z - iz; // Дробные координаты внутри ячейки.
            float u = Fade(fx), v = Fade(fz); // Сглаженные веса.
            float n00 = DotGrad(ix, iz, seed, fx, fz); // Четыре угла ячейки.
            float n10 = DotGrad(ix + 1, iz, seed, fx - 1f, fz);
            float n01 = DotGrad(ix, iz + 1, seed, fx, fz - 1f);
            float n11 = DotGrad(ix + 1, iz + 1, seed, fx - 1f, fz - 1f);
            float nx0 = Mathf.Lerp(n00, n10, u); // Интерполяция по X.
            float nx1 = Mathf.Lerp(n01, n11, u);
            float raw = Mathf.Lerp(nx0, nx1, v); // Интерполяция по Z.
            return Mathf.Clamp01(raw * 0.70710678f + 0.5f); // Нормировка в 0..1.
        }

        // Многооктавный фрактальный шум Перлина (FBM): сумма октав с лакунарностью и затуханием, результат 0..1.
        public static float Fbm(float x, float z, int octaves, float lacunarity, float gain, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f, fx = x, fz = z; // Накопители и текущая частота.
            for (int i = 0; i < octaves; i++) // По октавам.
            {
                sum += Perlin01(fx, fz, seed + i * 977) * amp; // Вклад октавы.
                norm += amp; // Сумма амплитуд.
                amp *= gain; // Затухание.
                fx *= lacunarity; fz *= lacunarity; // Рост частоты.
            }
            return sum / Mathf.Max(1e-5f, norm); // Нормированный результат 0..1.
        }

        // Ridged-многофрактал на Перлине: острые скалистые гребни (1 − |2n − 1|, возведённое в квадрат), результат 0..1.
        public static float RidgedFbm(float x, float z, int octaves, float lacunarity, float gain, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f, fx = x, fz = z; // Накопители.
            for (int i = 0; i < octaves; i++) // По октавам.
            {
                float n = Perlin01(fx, fz, seed + i * 1319); // Базовая октава.
                float r = 1f - Mathf.Abs(n * 2f - 1f); // Хребет на нулевой линии.
                sum += r * r * amp; // Квадрат заостряет гребень.
                norm += amp; amp *= gain; fx *= lacunarity; fz *= lacunarity; // Следующая октава.
            }
            return sum / Mathf.Max(1e-5f, norm); // 0..1.
        }

        // --- Тайлящийся Перлин для бесшовных текстур слоёв Terrain (u,v в 0..1) ---
        static float TileablePerlin01(float x, float y, int period, int seed)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y); // Узел.
            float fx = x - ix, fy = y - iy; // Дробные части.
            float u = Fade(fx), v = Fade(fy); // Сглаживание.
            int x0 = ((ix % period) + period) % period, x1 = (x0 + 1) % period; // Заворачиваем координаты решётки.
            int y0 = ((iy % period) + period) % period, y1 = (y0 + 1) % period;
            float n00 = DotGrad(x0, y0, seed, fx, fy); // Четыре угла с заворотом (бесшовность).
            float n10 = DotGrad(x1, y0, seed, fx - 1f, fy);
            float n01 = DotGrad(x0, y1, seed, fx, fy - 1f);
            float n11 = DotGrad(x1, y1, seed, fx - 1f, fy - 1f);
            float raw = Mathf.Lerp(Mathf.Lerp(n00, n10, u), Mathf.Lerp(n01, n11, u), v); // Бикубическая интерполяция.
            return Mathf.Clamp01(raw * 0.70710678f + 0.5f); // 0..1.
        }

        // Тайлящийся многооктавный Перлин: basePeriod ячеек по стороне текстуры, каждая следующая октава удваивает период.
        public static float TileableFbm(float u, float v, int basePeriod, int octaves, float gain, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f; int period = Mathf.Max(1, basePeriod); // Накопители и период.
            for (int i = 0; i < octaves; i++) // По октавам.
            {
                sum += TileablePerlin01(u * period, v * period, period, seed + i * 811) * amp; // Октава.
                norm += amp; amp *= gain; period *= 2; // Затухание и удвоение частоты (период остаётся целым — шов сходится).
            }
            return sum / Mathf.Max(1e-5f, norm); // 0..1.
        }
    }
}
