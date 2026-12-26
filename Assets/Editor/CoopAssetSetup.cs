using System; // Type.
using System.IO; // Directory/File.
using Unity.Netcode; // NetworkObject.
using UnityEditor; // AssetDatabase/PrefabUtility.
using UnityEngine; // GameObject.

namespace LunarVan.EditorTools // Редакторные инструменты.
{
    /// <summary>
    /// Создаёт сетевые префабы кооператива (v0.32): CoopSession и CoopPlayer в Resources/Prototype/Coop.
    /// NGO требует настоящие prefab-ассеты с ненулевым GlobalObjectIdHash — фиксируем стабильные hash в YAML префаба.
    /// </summary>
    public static class CoopAssetSetup
    {
        const string Dir = "Assets/Resources/Prototype/Coop"; // Папка Resources.

        [MenuItem("Lunar Board → Пересобрать сетевые префабы (Coop)")]
        public static void EnsureAssets()
        {
            Directory.CreateDirectory(Dir); // Создаём папку.
            AssetDatabase.Refresh(); // Импортируем новые скрипты.
            EnsurePrefab("CoopSession", typeof(CoopSessionNetwork)); // Сессия.
            EnsurePrefab("CoopPlayer", typeof(CoopPlayerNetwork)); // Игрок.
            AssetDatabase.SaveAssets(); // Сохраняем.
            AssetDatabase.Refresh(); // Обновляем ассеты.
        }

        static void EnsurePrefab(string name, Type behaviourType)
        {
            string path = Dir + "/" + name + ".prefab"; // Путь.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) AssetDatabase.DeleteAsset(path); // Пересоздаём с актуальными ссылками на скрипты.
            GameObject go = new GameObject(name); // Временный объект.
            go.AddComponent<NetworkObject>(); // NetworkObject.
            go.AddComponent(behaviourType); // NetworkBehaviour (файл скрипта назван по классу).
            PrefabUtility.SaveAsPrefabAsset(go, path); // Сохраняем как prefab-ассет.
            UnityEngine.Object.DestroyImmediate(go); // Убираем временный.
            // NGO требует ненулевой стабильный GlobalObjectIdHash в самом prefab-ассете (runtime-generated префабы не поддерживаются).
            uint fixedHash = name == "CoopPlayer" ? 0x504C4159u : 0x434F4F50u; // "PLAY" / "COOP".
            string[] lines = File.ReadAllLines(path); bool patched = false; // Правим YAML префаба.
            for (int i = 0; i < lines.Length; i++) if (lines[i].TrimStart().StartsWith("GlobalObjectIdHash:")) { lines[i] = "  GlobalObjectIdHash: " + fixedHash; patched = true; } // Стабильный hash.
            if (patched) File.WriteAllLines(path, lines); // Записываем.
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate); // Переимпортируем.
            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(path); // Проверка.
            bool hasBehaviour = saved != null && saved.GetComponent(behaviourType) != null; // Скрипт привязан?
            Debug.Log($"[CoopAssetSetup] {name}: GlobalObjectIdHash={fixedHash} patched={patched} behaviour={hasBehaviour}"); // Лог.
            if (!hasBehaviour) Debug.LogError($"[CoopAssetSetup] Не удалось привязать {behaviourType.Name} к {name}.prefab"); // Ошибка.
        }
    }
}
