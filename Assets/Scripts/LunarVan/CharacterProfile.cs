using System; // Serializable.
using UnityEngine; // Color, Mathf, PlayerPrefs, JsonUtility, Random.

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Профиль персонажа (v0.26): никнейм, внешность (телосложение, кожа, причёска/цвет волос, лицо/борода/визор)
    /// и гражданская одежда под скафандром (стиль кофты/комбинезона и цвет ткани).
    /// Хранится в PlayerPrefs (JSON + отдельные ключи) и передаётся по сети в PlayerNetworkState.
    /// </summary>
    [Serializable]
    public class CharacterProfile
    {
        public const string PrefKey = "lv_character_profile"; // Основной ключ PlayerPrefs (JSON).
        public const float BuildMin = 0.85f, BuildMax = 1.15f; // Допустимая ширина/плотность торса и плеч.
        public const int HairstyleCount = 5; // 5 вариантов причёски.
        public const int FaceStyleCount = 4; // 4 варианта лица/деталей.
        public const int OutfitStyleCount = 4; // 4 гражданских комплекта одежды.
        public const int NicknameMaxLength = 20; // Максимальная длина позывного.

        // --- Сохраняемые поля (public — для JsonUtility и сети) ---
        public string profileId = ""; // v1.12: постоянный уникальный ID профиля (GUID) — ключ инвентарей игроков в кооп-сейвах.
        public string nickname = ""; // Позывной (никнейм).
        public float build = 1f; // Телосложение 0.85..1.15 (ширина/плотность торса и плеч по X/Z).
        public float skinTone = 0.5f; // Оттенок кожи 0..1.
        public int hairstyle = 0; // Причёска 0..4.
        public float hairColor = 0.2f; // Цвет волос 0..1 (палитра от тёмного к светлому/седому).
        public int faceStyle = 0; // Лицо/детали 0..3 (чистое, борода, тактический визор, борода+визор).
        public int outfitStyle = 0; // Гражданский комплект 0..3.
        public float clothColor = 0.55f; // Основной цвет ткани 0..1.
        // v1.17.3: 4 независимых цвета слотов скафандра (0..1, палитра; 0 = базовый цвет по умолчанию). Синхронизируются по сети JSON-профилем.
        public float helmetColor = 0f; // Mat_Helmet_Body — цвет корпуса шлема.
        public float jacketColor = 0f; // Mat_Suit_Jacket — цвет куртки/рукавов.
        public float pantsColor = 0f;  // Mat_Suit_Pants — цвет штанов.
        public float bootsColor = 0f;  // Mat_Suit_Boots — цвет сапог.

        public static readonly string[] HairstyleNames = { "Короткая", "Ирокез", "Пучок", "Длинные", "Бритый" }; // Названия причёсок.
        public static readonly string[] FaceStyleNames = { "Чистое лицо", "Борода", "Тактический визор", "Борода + визор" }; // Названия лиц/деталей.
        public static readonly string[] OutfitStyleNames = { "Техник", "Пилот", "Инженер", "Исследователь" }; // Названия гражданских комплектов.

        static CharacterProfile _current; // Текущий профиль (ленивая загрузка из PlayerPrefs).

        // Текущий профиль: при первом обращении загружается из PlayerPrefs (или создаётся случайный позывной).
        public static CharacterProfile Current
        {
            get { if (_current == null) Load(); return _current; } // Ленивая загрузка.
            set { _current = value; } // Для тестов/внутреннего использования.
        }

        // v1.12: уникальный постоянный ID профиля (генерируется один раз и сохраняется в PlayerPrefs).
        public string ProfileId { get { EnsureId(); return profileId; } }
        public void EnsureId() { if (string.IsNullOrEmpty(profileId)) profileId = Guid.NewGuid().ToString("N").Substring(0, 12); }

        // Создаёт новый профиль со случайным позывным «Пилот_XX» и значениями по умолчанию.
        public static CharacterProfile CreateDefault()
        {
            CharacterProfile p = new CharacterProfile(); // Новый профиль.
            p.nickname = GenerateNickname(); // Случайный позывной.
            p.Sanitize(); // Нормализация.
            return p; // Готово.
        }

        // Генерирует случайный позывной вида «Пилот_01»..«Пилот_99».
        public static string GenerateNickname()
        {
            return "Пилот_" + UnityEngine.Random.Range(1, 100).ToString("00"); // Случайный номер 01..99.
        }

        // Загружает профиль из PlayerPrefs (JSON, с запасным чтением отдельных ключей); при отсутствии создаёт и сохраняет новый.
        public static CharacterProfile Load()
        {
            CharacterProfile p = null; // Результат.
            if (PlayerPrefs.HasKey(PrefKey)) // Есть JSON профиля.
            {
                string json = PlayerPrefs.GetString(PrefKey, ""); // Читаем.
                if (!string.IsNullOrEmpty(json)) { try { p = JsonUtility.FromJson<CharacterProfile>(json); } catch { p = null; } } // Разбор JSON.
            }
            if (p == null && PlayerPrefs.HasKey("lv_char_nickname")) // Запасной вариант: отдельные ключи.
            {
                p = new CharacterProfile
                {
                    nickname = PlayerPrefs.GetString("lv_char_nickname", ""), build = PlayerPrefs.GetFloat("lv_char_build", 1f),
                    skinTone = PlayerPrefs.GetFloat("lv_char_skin", 0.5f), hairstyle = PlayerPrefs.GetInt("lv_char_hairstyle", 0),
                    hairColor = PlayerPrefs.GetFloat("lv_char_haircolor", 0.2f), faceStyle = PlayerPrefs.GetInt("lv_char_face", 0),
                    outfitStyle = PlayerPrefs.GetInt("lv_char_outfit", 0), clothColor = PlayerPrefs.GetFloat("lv_char_clothcolor", 0.55f),
                    helmetColor = PlayerPrefs.GetFloat("lv_char_helmetcolor", 0f), jacketColor = PlayerPrefs.GetFloat("lv_char_jacketcolor", 0f),
                    pantsColor = PlayerPrefs.GetFloat("lv_char_pantscolor", 0f), bootsColor = PlayerPrefs.GetFloat("lv_char_bootscolor", 0f)
                };
            }
            bool fresh = p == null; // Профиля ещё не было.
            if (p == null) p = CreateDefault(); // Создаём профиль по умолчанию.
            bool hadId = !string.IsNullOrEmpty(p.profileId); // v1.12: был ли уже ID профиля.
            p.Sanitize(); // Нормализуем значения (в т.ч. генерируем profileId).
            _current = p; // Запоминаем текущий.
            if (fresh || !hadId) WritePrefs(p); // Первый запуск/старый профиль без ID — сразу сохраняем (ID стабилен между запусками).
            return p; // Результат.
        }

        // Сохраняет переданный профиль (или текущий) в PlayerPrefs.
        public static void Save(CharacterProfile profile = null)
        {
            CharacterProfile p = profile ?? _current ?? Load(); // Какой профиль сохранять.
            p.Sanitize(); // Нормализация.
            _current = p; // Текущий.
            WritePrefs(p); // Запись JSON + отдельных ключей.
        }

        static void WritePrefs(CharacterProfile p)
        {
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(p)); // JSON целиком.
            PlayerPrefs.SetString("lv_char_nickname", p.nickname); // Отдельные ключи (удобно для отладки/совместимости).
            PlayerPrefs.SetFloat("lv_char_build", p.build);
            PlayerPrefs.SetFloat("lv_char_skin", p.skinTone);
            PlayerPrefs.SetInt("lv_char_hairstyle", p.hairstyle);
            PlayerPrefs.SetFloat("lv_char_haircolor", p.hairColor);
            PlayerPrefs.SetInt("lv_char_face", p.faceStyle);
            PlayerPrefs.SetInt("lv_char_outfit", p.outfitStyle);
            PlayerPrefs.SetFloat("lv_char_clothcolor", p.clothColor);
            PlayerPrefs.SetFloat("lv_char_helmetcolor", p.helmetColor); PlayerPrefs.SetFloat("lv_char_jacketcolor", p.jacketColor);
            PlayerPrefs.SetFloat("lv_char_pantscolor", p.pantsColor); PlayerPrefs.SetFloat("lv_char_bootscolor", p.bootsColor);
            PlayerPrefs.Save(); // Сбрасываем на диск.
        }

        // Нормализует все поля: никнейм (не пустой, без переводов строк, <=20 символов), диапазоны ползунков и индексов.
        public void Sanitize()
        {
            EnsureId(); // v1.12: постоянный уникальный ID профиля.
            if (string.IsNullOrWhiteSpace(nickname)) nickname = GenerateNickname(); // Пустой — генерируем.
            nickname = nickname.Replace("\n", " ").Replace("\r", " ").Replace("\t", " ").Trim(); // Убираем управляющие символы.
            if (nickname.Length > NicknameMaxLength) nickname = nickname.Substring(0, NicknameMaxLength); // Ограничиваем длину.
            if (string.IsNullOrEmpty(nickname)) nickname = GenerateNickname(); // После очистки не пустой.
            build = Mathf.Clamp(float.IsNaN(build) || float.IsInfinity(build) ? 1f : build, BuildMin, BuildMax); // 0.85..1.15.
            skinTone = Mathf.Clamp01(float.IsNaN(skinTone) ? 0.5f : skinTone); // 0..1.
            hairColor = Mathf.Clamp01(float.IsNaN(hairColor) ? 0.2f : hairColor); // 0..1.
            clothColor = Mathf.Clamp01(float.IsNaN(clothColor) ? 0.55f : clothColor); // 0..1.
            helmetColor = Mathf.Clamp01(float.IsNaN(helmetColor) ? 0f : helmetColor); jacketColor = Mathf.Clamp01(float.IsNaN(jacketColor) ? 0f : jacketColor);
            pantsColor = Mathf.Clamp01(float.IsNaN(pantsColor) ? 0f : pantsColor); bootsColor = Mathf.Clamp01(float.IsNaN(bootsColor) ? 0f : bootsColor); // v1.17.3: слоты скафандра.
            hairstyle = ((hairstyle % HairstyleCount) + HairstyleCount) % HairstyleCount; // 0..4.
            faceStyle = ((faceStyle % FaceStyleCount) + FaceStyleCount) % FaceStyleCount; // 0..3.
            outfitStyle = ((outfitStyle % OutfitStyleCount) + OutfitStyleCount) % OutfitStyleCount; // 0..3.
        }

        // Копия профиля (для рабочей копии в меню и сетевых снимков).
        public CharacterProfile Clone()
        {
            EnsureId(); // v1.12: копия сохраняет тот же ID профиля.
            return new CharacterProfile { profileId = profileId, nickname = nickname, build = build, skinTone = skinTone, hairstyle = hairstyle, hairColor = hairColor, faceStyle = faceStyle, outfitStyle = outfitStyle, clothColor = clothColor, helmetColor = helmetColor, jacketColor = jacketColor, pantsColor = pantsColor, bootsColor = bootsColor }; // Копия полей.
        }

        // Копирует значения из другого профиля (null-safe).
        public void CopyFrom(CharacterProfile other)
        {
            if (other == null) return; // Нечего копировать.
            if (!string.IsNullOrEmpty(other.profileId)) profileId = other.profileId; // v1.12: сохраняем уникальный ID профиля.
            nickname = other.nickname; build = other.build; skinTone = other.skinTone; hairstyle = other.hairstyle; hairColor = other.hairColor; faceStyle = other.faceStyle; outfitStyle = other.outfitStyle; clothColor = other.clothColor; // Поля.
            helmetColor = other.helmetColor; jacketColor = other.jacketColor; pantsColor = other.pantsColor; bootsColor = other.bootsColor; // v1.17.3: цвета слотов скафандра.
            Sanitize(); // Нормализация.
        }

        // --- Цветовые преобразования для 3D-модели ---
        // Оттенок кожи: тёмный → средний → светлый (0 — самый тёмный, 1 — самый светлый).
        public Color SkinColor
        {
            get
            {
                float t = Mathf.Clamp01(skinTone); // 0..1.
                Color deep = new Color(0.35f, 0.22f, 0.15f), medium = new Color(0.73f, 0.52f, 0.38f), fair = new Color(0.95f, 0.80f, 0.69f); // Палитра.
                return t < 0.5f ? Color.Lerp(deep, medium, t * 2f) : Color.Lerp(medium, fair, (t - 0.5f) * 2f); // Плавный переход.
            }
        }

        // Цвет волос: палитра тёмный → каштан → рыжий → блонд → седина → белый.
        public Color HairToneColor
        {
            get
            {
                Color[] pal = { new Color(0.08f, 0.06f, 0.05f), new Color(0.28f, 0.16f, 0.09f), new Color(0.55f, 0.22f, 0.08f), new Color(0.82f, 0.68f, 0.38f), new Color(0.72f, 0.74f, 0.78f), new Color(0.95f, 0.94f, 0.90f) }; // Палитра.
                float f = Mathf.Clamp01(hairColor) * (pal.Length - 1); int i = Mathf.Min(pal.Length - 2, Mathf.FloorToInt(f)); // Сегмент.
                return Color.Lerp(pal[i], pal[i + 1], f - i); // Плавный переход.
            }
        }

        // Основной цвет гражданской ткани: сталь → олива → бордо → песок → бирюза → графит.
        public Color ClothTintColor
        {
            get
            {
                Color[] pal = { new Color(0.18f, 0.32f, 0.48f), new Color(0.33f, 0.38f, 0.22f), new Color(0.46f, 0.17f, 0.19f), new Color(0.62f, 0.52f, 0.36f), new Color(0.14f, 0.44f, 0.45f), new Color(0.24f, 0.26f, 0.30f) }; // Палитра.
                float f = Mathf.Clamp01(clothColor) * (pal.Length - 1); int i = Mathf.Min(pal.Length - 2, Mathf.FloorToInt(f)); // Сегмент.
                return Color.Lerp(pal[i], pal[i + 1], f - i); // Плавный переход.
            }
        }

        // Цвет штанов гражданского комплекта (затемнённый вариант основной ткани).
        public Color ClothPantsColor => Color.Lerp(ClothTintColor, new Color(0.08f, 0.09f, 0.11f), 0.48f); // Штаны темнее кофты.
        // Второстепенный акцент гражданской одежды (светлее/контрастнее).
        public Color ClothAccentColor => Color.Lerp(ClothTintColor, Color.white, 0.35f); // Воротник/манжеты/полосы.
        // v1.17.3: палитры 4 слотов скафандра (0 = базовый цвет по умолчанию: молочно-белый / серый сапог).
        static readonly Color[] SuitSlotPalette = {
            new Color(0.87f, 0.84f, 0.77f), new Color(0.78f, 0.72f, 0.60f), new Color(0.46f, 0.48f, 0.33f), new Color(0.30f, 0.42f, 0.55f),
            new Color(0.56f, 0.56f, 0.55f), new Color(0.20f, 0.22f, 0.26f), new Color(0.55f, 0.16f, 0.13f), new Color(0.86f, 0.38f, 0.10f)
        };
        static readonly Color[] BootsSlotPalette = {
            new Color(0.64f, 0.64f, 0.62f), new Color(0.78f, 0.77f, 0.72f), new Color(0.42f, 0.33f, 0.24f), new Color(0.28f, 0.33f, 0.22f),
            new Color(0.24f, 0.28f, 0.34f), new Color(0.16f, 0.17f, 0.19f), new Color(0.55f, 0.18f, 0.14f), new Color(0.80f, 0.42f, 0.12f)
        };
        static Color SlotPaletteColor(Color[] pal, float t)
        {
            float f = Mathf.Clamp01(t) * (pal.Length - 1); int i = Mathf.Min(pal.Length - 2, Mathf.FloorToInt(f));
            return Color.Lerp(pal[i], pal[i + 1], f - i);
        }
        public Color HelmetColor => SlotPaletteColor(SuitSlotPalette, helmetColor); // Ползунок 1: цвет корпуса шлема.
        public Color JacketColor => SlotPaletteColor(SuitSlotPalette, jacketColor); // Ползунок 2: цвет куртки/рукавов.
        public Color PantsColor => SlotPaletteColor(SuitSlotPalette, pantsColor);   // Ползунок 3: цвет штанов.
        public Color BootsColor => SlotPaletteColor(BootsSlotPalette, bootsColor);  // Ползунок 4: цвет сапог.
        // Цвет скафандра (когда надета куртка/штаны) — прежний светло-серо-голубой.
        public static readonly Color SuitSleeveColor = new Color(0.87f, 0.84f, 0.77f); // v0.88: рукава/база скафандра — тёплый молочно-белый.
        public static readonly Color SuitPantsColor = new Color(0.85f, 0.82f, 0.75f); // v0.88: базовые штаны скафандра — молочно-белые.
    }
}
