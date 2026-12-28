using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio; // AudioMixer, AudioMixerGroup.

namespace LunarVan.EditorTools // Редакторные инструменты проекта.
{
    /// <summary>
    /// Создаёт (или проверяет) MainAudioMixer в Resources/Audio: мастер-группа + дочерние SFX, Music, VoiceChat
    /// с открытыми параметрами громкости MasterVolume / SFXVolume / MusicVolume / VoiceChatVolume.
    /// Использует внутренние типы UnityEditor.Audio через рефлексию (CreateMixerControllerAtPath, CreateNewGroup, AddChildToParent, AddExposedParameter).
    /// </summary>
    public static class AudioMixerSetup
    {
        public const string MixerFolder = "Assets/Resources/Audio"; // Папка ресурсов звука.
        public const string MixerPath = MixerFolder + "/MainAudioMixer.mixer"; // Путь ассета микшера.
        public static readonly string[] ExposedNames = { "MasterVolume", "SFXVolume", "MusicVolume", "VoiceChatVolume", "DialogueVolume" }; // Имена параметров громкости (+ v1.23 DialogueVolume).
        public static readonly string[] GroupNames = { "Master", "SFX", "Music", "VoiceChat", "Dialogue" }; // Группы (Master — мастер-группа; v1.23: + Dialogue).

        // Создаёт MainAudioMixer, если его ещё нет; возвращает true при успехе/наличии корректного ассета.
        public static bool EnsureMixer()
        {
            try
            {
                Directory.CreateDirectory(MixerFolder); // Папка Resources/Audio.
                AssetDatabase.Refresh(); // Обновляем базу.
                AudioMixer existing = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath); // Уже есть?
                if (existing != null && IsMixerReady(existing)) return true; // Уже корректный — не пересоздаём.
                if (existing != null && TryAddDialogueGroup(existing)) return true; // v1.23: старый микшер без Dialogue — аккуратно дописываем группу, не меняя GUID'ы.
                if (File.Exists(MixerPath)) AssetDatabase.DeleteAsset(MixerPath); // Битый/неполный — удаляем и создаём заново.
                Assembly asm = typeof(Editor).Assembly; // Сборка UnityEditor.
                Type ctrlType = asm.GetType("UnityEditor.Audio.AudioMixerController", true); // Внутренний контроллер микшера.
                Type groupType = asm.GetType("UnityEditor.Audio.AudioMixerGroupController", true); // Группа.
                Type pathType = asm.GetType("UnityEditor.Audio.AudioParameterPath", true); // Путь параметра.
                Type exposedType = asm.GetType("UnityEditor.Audio.ExposedAudioParameter", true); // Открытый параметр.
                BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static; // Флаги.
                MethodInfo create = ctrlType.GetMethod("CreateMixerControllerAtPath", any); // Создать ассет микшера.
                object controller = create.Invoke(null, new object[] { MixerPath }); // Создаём.
                if (controller == null) { Debug.LogError("[LunarVan] Не удалось создать MainAudioMixer"); return false; }
                object master = ctrlType.GetProperty("masterGroup", any).GetValue(controller); // Мастер-группа.
                MethodInfo createGroup = ctrlType.GetMethod("CreateNewGroup", any); // Новая группа.
                MethodInfo addChild = ctrlType.GetMethod("AddChildToParent", any); // Вложить в родителя.
                MethodInfo assignVol = groupType.GetMethod("SetValueForVolume", any); // Установить громкость (0 дБ).
                object targetSnap = ctrlType.GetProperty("TargetSnapshot", any).GetValue(controller); // Целевой снимок.
                if (assignVol != null && targetSnap != null) assignVol.Invoke(master, new object[] { controller, targetSnap, 0f }); // Master = 0 дБ.
                object[] groups = new object[GroupNames.Length]; groups[0] = master; // Группы по порядку (включая v1.23 Dialogue).
                for (int i = 1; i < GroupNames.Length; i++) // Создаём SFX, Music, VoiceChat.
                {
                    object g = createGroup.Invoke(controller, new object[] { GroupNames[i], false }); // Новая группа.
                    addChild.Invoke(controller, new object[] { g, master }); // Дочерняя мастер-группе.
                    if (assignVol != null && targetSnap != null) assignVol.Invoke(g, new object[] { controller, targetSnap, 0f }); // Громкость 0 дБ.
                    groups[i] = g; // Запоминаем.
                }
                MethodInfo getVolGuid = groupType.GetMethod("GetGUIDForVolume", any); // GUID параметра громкости группы.
                PropertyInfo exposedProp = ctrlType.GetProperty("exposedParameters", any); // Массив открытых параметров (с сеттером).
                FieldInfo guidField = exposedType.GetField("guid", any); FieldInfo nameField = exposedType.GetField("name", any); // Поля ExposedAudioParameter.
                Array arr = Array.CreateInstance(exposedType, groups.Length); // Создаём массив открытых параметров.
                for (int i = 0; i < groups.Length; i++) // Заполняем: громкость группы + понятное имя.
                {
                    object el = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(exposedType); // Экземпляр структуры.
                    guidField.SetValue(el, getVolGuid.Invoke(groups[i], null)); // GUID параметра громкости.
                    nameField.SetValue(el, ExposedNames[i]); // Имя: MasterVolume / SFXVolume / MusicVolume / VoiceChatVolume.
                    arr.SetValue(el, i); // В массив.
                }
                exposedProp.SetValue(controller, arr); // Открываем параметры в микшере.
                EditorUtility.SetDirty((UnityEngine.Object)controller); // Помечаем изменённым.
                AssetDatabase.SaveAssets(); // Сохраняем.
                AssetDatabase.Refresh(); // Обновляем.
                AudioMixer created = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath); // Читаем результат.
                bool ok = created != null && IsMixerReady(created); // Проверяем.
                Debug.Log("[LunarVan] MainAudioMixer " + (ok ? "готов" : "НЕ готов") + ": " + MixerPath + " (Master, SFX, Music, VoiceChat, Dialogue)"); // Лог.
                return ok; // Результат.
            }
            catch (Exception e) { Debug.LogError("[LunarVan] Ошибка создания MainAudioMixer: " + e); return false; } // Ошибка.
        }

        // v1.23: добавляет группу Dialogue и открытый параметр DialogueVolume в уже существующий MainAudioMixer, сохраняя его GUID и все ссылки.
        static bool TryAddDialogueGroup(AudioMixer existing)
        {
            try
            {
                if (existing == null) return false; // Нет микшера.
                AudioMixerGroup[] dialogue = existing.FindMatchingGroups("Dialogue"); // Уже есть?
                if (dialogue != null && dialogue.Length > 0) return false; // Пусть решает обычная проверка/пересоздание.
                UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(MixerPath); // Ассеты микшера (включая внутренний контроллер).
                Type ctrlType = typeof(Editor).Assembly.GetType("UnityEditor.Audio.AudioMixerController", true); // Тип контроллера.
                object controller = null; // Ищем контроллер.
                if (assets != null) for (int i = 0; i < assets.Length; i++) if (assets[i] != null && assets[i].GetType() == ctrlType) { controller = assets[i]; break; }
                if (controller == null) return false; // Не нашли — пусть сработает пересоздание.
                Type groupType = typeof(Editor).Assembly.GetType("UnityEditor.Audio.AudioMixerGroupController", true); // Тип группы.
                Type exposedType = typeof(Editor).Assembly.GetType("UnityEditor.Audio.ExposedAudioParameter", true); // Тип открытого параметра.
                BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static; // Флаги.
                object master = ctrlType.GetProperty("masterGroup", any).GetValue(controller); // Мастер-группа.
                MethodInfo createGroup = ctrlType.GetMethod("CreateNewGroup", any); // Новая группа.
                MethodInfo addChild = ctrlType.GetMethod("AddChildToParent", any); // Вложить в родителя.
                MethodInfo assignVol = groupType.GetMethod("SetValueForVolume", any); // Громкость 0 дБ.
                object targetSnap = ctrlType.GetProperty("TargetSnapshot", any).GetValue(controller); // Целевой снимок.
                object g = createGroup.Invoke(controller, new object[] { "Dialogue", false }); // Создаём группу Dialogue.
                addChild.Invoke(controller, new object[] { g, master }); // Дочерняя мастер-группе (как SFX/Music/VoiceChat).
                if (assignVol != null && targetSnap != null) assignVol.Invoke(g, new object[] { controller, targetSnap, 0f }); // 0 дБ.
                MethodInfo getVolGuid = groupType.GetMethod("GetGUIDForVolume", any); // GUID параметра громкости группы.
                PropertyInfo exposedProp = ctrlType.GetProperty("exposedParameters", any); // Открытые параметры.
                FieldInfo guidField = exposedType.GetField("guid", any); FieldInfo nameField = exposedType.GetField("name", any); // Поля структуры.
                Array oldArr = exposedProp.GetValue(controller) as Array; // Существующие открытые параметры.
                int oldLen = oldArr != null ? oldArr.Length : 0; // Сколько было.
                Array arr = Array.CreateInstance(exposedType, oldLen + 1); // Новый массив (+ DialogueVolume).
                for (int i = 0; i < oldLen; i++) arr.SetValue(oldArr.GetValue(i), i); // Переносим старые.
                object el = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(exposedType); // Новая структура.
                guidField.SetValue(el, getVolGuid.Invoke(g, null)); nameField.SetValue(el, "DialogueVolume"); arr.SetValue(el, oldLen); // DialogueVolume.
                exposedProp.SetValue(controller, arr); // Записываем.
                EditorUtility.SetDirty((UnityEngine.Object)controller); AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); // Сохраняем.
                AudioMixer updated = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath); // Перечитываем.
                bool ok = updated != null && IsMixerReady(updated); // Проверяем.
                Debug.Log("[LunarVan] MainAudioMixer: добавлена группа Dialogue в существующий микшер — " + (ok ? "OK" : "не удалось")); // Лог.
                return ok; // Результат.
            }
            catch (Exception e) { Debug.LogWarning("[LunarVan] Не удалось дописать Dialogue в MainAudioMixer: " + e.Message); return false; } // Не вышло — сработает пересоздание.
        }

        // Проверяет, что микшер содержит все нужные группы и открытые параметры громкости.
        public static bool IsMixerReady(AudioMixer mixer)
        {
            if (mixer == null) return false; // Нет микшера.
            AudioMixerGroup[] found = mixer.FindMatchingGroups("Master"); // Мастер-группа.
            if (found == null || found.Length == 0) return false; // Нет мастера.
            for (int i = 1; i < GroupNames.Length; i++) // Дочерние группы.
            {
                AudioMixerGroup[] g = mixer.FindMatchingGroups(GroupNames[i]); // Ищем группу.
                if (g == null || g.Length == 0) return false; // Нет группы.
            }
            for (int i = 0; i < ExposedNames.Length; i++) // Открытые параметры.
            {
                float v = 0f; if (!mixer.GetFloat(ExposedNames[i], out v)) return false; // Параметр не открыт — не готов (GetFloat работает и в редакторе без Play Mode).
            }
            return true; // Всё на месте.
        }
    }
}
