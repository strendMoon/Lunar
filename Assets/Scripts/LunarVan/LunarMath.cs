using UnityEngine; // Подключаем базовые типы Unity: Vector3, Mathf, Quaternion и т. д.

namespace LunarVan // Все скрипты игры лежат в одном пространстве имён, чтобы не писать длинные пути.
{
    /// <summary>
    /// Математические помощники прототипа: сферическая геометрия, детерминированный шум и интерполяция.
    /// Здесь нет ни одного MonoBehaviour — это чистая математика, которую можно вызывать откуда угодно.
    /// </summary>
    public static class LunarMath
    {
        public const float GoldenAngle = 2.39996323f; // «Золотой угол» — удобен для равномерного разброса точек по сфере.

        // «Верх» в точке pos для планеты с центром center — это просто направление от центра к точке.
        public static Vector3 Up(Vector3 pos, Vector3 center)
        {
            return (pos - center).normalized; // Вычитаем центр, нормируем длину до 1 — получаем локальную нормаль.
        }

        // Убирает из вектора составляющую вдоль up: получается вектор, лежащий в касательной плоскости.
        public static Vector3 Tangent(Vector3 v, Vector3 up)
        {
            return v - up * Vector3.Dot(v, up); // v минус проекция на up.
        }

        // Перевести направление (единичный вектор) в точку на сфере радиуса radius вокруг center.
        public static Vector3 OnSphere(Vector3 center, Vector3 dir, float radius)
        {
            return center + dir.normalized * radius; // center + направление × радиус.
        }

        // Детерминированная «случайность» из трёх целых координат и сида: одинаковый вход — одинаковый выход.
        public static float Hash01(int x, int y, int z, int seed)
        {
            unchecked // Отключаем проверку переполнения: целочисленное переполнение здесь — часть алгоритма.
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + seed * 1274126177); // Смешиваем координаты и сид.
                h = (h ^ (h >> 13)) * 1274126177u; // Первое перемешивание битов.
                h ^= h >> 16; // Второе перемешивание.
                return (h & 0x00FFFFFF) / 16777215f; // Берём 24 бита и переводим в диапазон [0..1].
            }
        }

        // Плавная ступенька 0→1 на отрезке [edge0..edge1] (аналог smoothstep из шейдеров).
        public static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0)); // Сначала нормируем x в 0..1 и обрезаем края.
            return t * t * (3f - 2f * t); // Кубическая формула даёт нулевую производную на концах — нет резких стыков.
        }

        // Трилинейный value-noise по точке p в диапазоне примерно [0..1].
        public static float ValueNoise(Vector3 p, int seed)
        {
            int ix = Mathf.FloorToInt(p.x); // Целая «левая» координата по X.
            int iy = Mathf.FloorToInt(p.y); // По Y.
            int iz = Mathf.FloorToInt(p.z); // По Z.
            float fx = p.x - ix, fy = p.y - iy, fz = p.z - iz; // Дробные части — веса внутри ячейки.
            float ux = fx * fx * (3f - 2f * fx); // Сглаживаем вес по X, чтобы шум был без «ступенек».
            float uy = fy * fy * (3f - 2f * fy); // По Y.
            float uz = fz * fz * (3f - 2f * fz); // По Z.
            // Восемь углов куба: значения хэша в каждой вершине ячейки.
            float c000 = Hash01(ix, iy, iz, seed), c100 = Hash01(ix + 1, iy, iz, seed);
            float c010 = Hash01(ix, iy + 1, iz, seed), c110 = Hash01(ix + 1, iy + 1, iz, seed);
            float c001 = Hash01(ix, iy, iz + 1, seed), c101 = Hash01(ix + 1, iy, iz + 1, seed);
            float c011 = Hash01(ix, iy + 1, iz + 1, seed), c111 = Hash01(ix + 1, iy + 1, iz + 1, seed);
            float x00 = Mathf.Lerp(c000, c100, ux); // Интерполяция по X на нижней грани.
            float x10 = Mathf.Lerp(c010, c110, ux); // По X на второй нижней грани.
            float x01 = Mathf.Lerp(c001, c101, ux); // По X на верхней грани.
            float x11 = Mathf.Lerp(c011, c111, ux); // По X на второй верхней грани.
            float y0 = Mathf.Lerp(x00, x10, uy); // Собираем нижнюю грань по Y.
            float y1 = Mathf.Lerp(x01, x11, uy); // Верхнюю грань по Y.
            return Mathf.Lerp(y0, y1, uz); // Финальная интерполяция по Z.
        }

        // Фрактальный шум: несколько октав value-noise с разной частотой и затуханием амплитуды.
        public static float Fbm(Vector3 p, int seed, int octaves = 4, float frequency = 1f, float lacunarity = 2.03f, float gain = 0.5f)
        {
            float sum = 0f; // Накопленная сумма.
            float amp = 1f; // Амплитуда текущей октавы.
            float norm = 0f; // Сумма амплитуд — нужна, чтобы результат остался в [0..1].
            float f = frequency; // Частота текущей октавы.
            for (int i = 0; i < octaves; i++) // Проходим по октавам.
            {
                sum += ValueNoise(p * f, seed + i * 1013) * amp; // Добавляем шум с текущей частотой и амплитудой.
                norm += amp; // Копим амплитуду для нормировки.
                amp *= gain; // Следующая октава слабее.
                f *= lacunarity; // и чаще.
            }
            return norm > 0f ? sum / norm : 0f; // Защита от деления на ноль.
        }

        // Плавное «догоняние» значения (экспоненциальное сглаживание), не зависящее от FPS.
        public static float Damp(float current, float target, float lambda, float deltaTime)
        {
            return Mathf.Lerp(current, target, 1f - Mathf.Exp(-lambda * deltaTime)); // Чем больше lambda — тем быстрее догоняем.
        }

        // То же самое, но для вектора.
        public static Vector3 Damp(Vector3 current, Vector3 target, float lambda, float deltaTime)
        {
            return Vector3.Lerp(current, target, 1f - Mathf.Exp(-lambda * deltaTime)); // Покоординатно через Lerp.
        }

        // Детерминированный генератор из сида: xorshift32. Возвращает новое число uint.
        public static uint Next(ref uint state)
        {
            state ^= state << 13; // Сдвиг влево и XOR.
            state ^= state >> 17; // Сдвиг вправо и XOR.
            state ^= state << 5; // Ещё один сдвиг и XOR.
            return state; // Получили новое псевдослучайное 32-битное число.
        }

        // Случайное число [0..1) из xorshift-состояния.
        public static float Next01(ref uint state)
        {
            return (Next(ref state) & 0x00FFFFFF) / 16777216f; // Берём 24 младших бита и делим на 2^24.
        }

        // Случайная точка на единичной сфере из состояния xorshift.
        public static Vector3 RandomDirection(ref uint state)
        {
            float z = Next01(ref state) * 2f - 1f; // Z в диапазоне [-1..1].
            float a = Next01(ref state) * Mathf.PI * 2f; // Азимут в [0..2π].
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z)); // Радиус кольца на данной высоте.
            return new Vector3(Mathf.Cos(a) * r, z, Mathf.Sin(a) * r); // Стандартная сферическая параметризация.
        }
    }
}
