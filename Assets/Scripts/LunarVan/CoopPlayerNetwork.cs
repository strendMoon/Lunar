using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace LunarVan // Пространство имён игры.
{
    /// <summary>
    /// Сетевой игрок (отдельный префаб на каждого подключившегося). Владелец отправляет своё состояние (мир или локально в фургоне),
    /// остальные видят удалённую 3D-модель без чужих камер/аудиослушателей: анимации ходьбы, 3D-шаги по поверхностям, экипировка,
    /// предмет в руках и голосовой источник в группе VoiceChat.
    /// </summary>
    public class CoopPlayerNetwork : NetworkBehaviour
    {
        const float SendInterval = 1f / 30f; // v1.73: 30 Гц отправка состояния владельцем (не спамим каждый кадр).
        public const float RemoteInterpolationDelay = 0.06f; // v1.73: буфер сглаживания удалённых игроков 0.05–0.07 с (без секундного шлейфа).
        const float ProfileInterval = 2f; // Редкая пересылка профиля (ник/внешность/одежда) для поздних подключений.

        WorldBootstrap _world; // Мир.
        Transform _visualRoot; // Контейнер удалённой 3D-модели.
        PlayerBody _body; // Тело удалённого игрока.
        HandItemVisualizer _hand; // Предмет в руке (третье лицо).
        bool _seated; // v0.95: удалённый игрок сидит в кресле (Seated в Animator, без Idle/Walk/Run/Jump).
        bool _inVanSpace; // v1.42: удалённый игрок находится в салоне/за рулём (для авто-двери на сервере).
        public bool RemoteInVanSpace => _inVanSpace; // v1.42: публичный доступ для VanRig.UpdateAutoDoor.
        // v1.41: сетевые компоненты префаба и NetworkVariable (предмет в руке, цвета скафандра, гибель).
        ClientNetworkTransform _netTransform; NetworkAnimator _netAnimator; bool _prefabBodyBound;
        CharacterController _charController; bool _remoteSeatAttached; // v1.68: жёсткая привязка удалённого прокси к якорю кресла + отключение CharacterController.
        public readonly NetworkVariable<FixedString64Bytes> HandItemId = new NetworkVariable<FixedString64Bytes>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // Текущий предмет в руке (NetworkVariable).
        public readonly NetworkVariable<FixedString64Bytes> NicknameNet = new NetworkVariable<FixedString64Bytes>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // v1.63: ник для 3D-плашки над головой удалённого игрока.
        public readonly NetworkVariable<float> SuitHelmetColor = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // Цвет шлема (палитра 0..1).
        public readonly NetworkVariable<float> SuitJacketColor = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // Цвет куртки/скафандра.
        public readonly NetworkVariable<float> SuitPantsColor = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // Цвет штанов.
        public readonly NetworkVariable<float> SuitBootsColor = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // Цвет сапог.
        public readonly NetworkVariable<bool> IsDeadNet = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // Гибель игрока (для наблюдателя/скрытия тела).
        public readonly NetworkVariable<float> HealthNet = new NetworkVariable<float>(100f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // v1.72: серверная HP для урона от падения (сервер снимает через NetworkVariable).
        public readonly NetworkVariable<bool> IsRagdollNet = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // v1.46: игрок в ragdoll (синхронизация по Hamachi/Radmin VPN).
        public readonly NetworkVariable<Vector3> RagdollImpulseNet = new NetworkVariable<Vector3>(Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner); // v1.46: импульс падения/попадания для одинакового «полёта сосиской» у всех.
        bool _netVarsHooked; string _netHandItem = ""; CharacterProfile _remoteProfile; // Кэш сетевых значений и профиль удалённого игрока.
        int _ownerAnimLastJump = -1, _ownerAnimLastLand = -1; // Счётчики для NetworkAnimator владельца.
        // v1.15: состояние гибели и ник удалённого напарника (для орбитального наблюдателя и экрана поражения всех игроков).
        public bool RemoteDead => _remoteReviveOverride ? false : (_remoteDeadState || IsDeadNet.Value); // v1.41/v1.65: гибель по сетевым снимкам/NetworkVariable (+ мгновенный override после ReviveClientRpc).
        bool _remoteDeadState; // Гибель из PlayerSyncState (фолбэк/совместимость).
        bool _remoteReviveOverride; // v1.65: только что воскрешён RPC — считаем живым до прихода NetworkVariable false (без мигания/скрытия тела).
        public string NetworkHandItemId => HandItemId.Value.ToString(); // Для тестов/отладки.
        public float NetworkHelmetColor => SuitHelmetColor.Value; public float NetworkJacketColor => SuitJacketColor.Value; // Для тестов.
        public float NetworkPantsColor => SuitPantsColor.Value; public float NetworkBootsColor => SuitBootsColor.Value; // Для тестов.
        public bool HasRemoteState => _hasState; // Получено ли хотя бы одно состояние (координаты/флаги валидны).
        public string RemoteNickname => string.IsNullOrEmpty(_remoteNickname) ? "Напарник" : _remoteNickname; // Ник для плашки наблюдателя.
        string _remoteNickname = "Напарник"; // Ник из профиля удалённого игрока.
        CoopVoiceChat _voice; // Голосовой источник (группа VoiceChat).
        bool _remoteBuilt; // Модель построена.
        bool _hasState; // Получено первое состояние.
        float _sendTimer, _profileTimer, _vaultTimer, _runStatsTimer; // Таймеры владельца (v1.12: + отправка инвентаря/экипировки хосту для save_coop.json; v1.25: + вклад в квоту).
        string _lastSentVault = ""; // Последний отправленный снимок инвентаря (не шлём одинаковый каждый тик).
        bool _vaultAckPending; // v1.12: нужно подтвердить хосту применение восстановленного инвентаря (ack).
        public string LastSentVaultJson => _lastSentVault; // Для тестов/отладки.
        public bool VaultAckPending => _vaultAckPending; // Для тестов/отладки.
        string _lastSentProfile = ""; // Профиль, отправленный владельцем.
        string _pendingProfile = ""; // Профиль, полученный до постройки модели.
        // Цели интерполяции удалённого игрока.
        Vector3 _targetWorldPos; Quaternion _targetWorldRot; Vector3 _targetVanLocalPos; Quaternion _targetVanLocalRot; // Цели.
        float _velX, _velZ, _speed; bool _grounded, _sprint, _remoteDriving; int _equipmentMask = -1; // Анимация/экипировка (+ v1.22: удалённый игрок за рулём).
        int _lastJump = -1, _lastLand = -1, _lastStep = -1, _lastHandUse = -1, _lastHandEquip = -1, _lastHandHoldPose = -1; bool _pendingJump, _pendingLand; // Счётчики (v1.19: + HoldPoseType).
        string _handItem = ""; // Текущий предмет для визуала.
        FixedString64Bytes _handItemFixed; // Последний полученный id.

        public bool IsRemoteVisualBuilt => _remoteBuilt; // Для тестов.
        public PlayerBody RemoteBody => _body; // Для тестов.
        public HandItemVisualizer RemoteHands => _hand; // Для тестов.
        public CoopVoiceChat Voice => _voice; // Для тестов (группа VoiceChat).

        public override void OnNetworkSpawn()
        {
            _world = CoopNetwork.World; // Мир (может быть ещё не загружен на клиенте).
            CoopNetwork.RegisterProxy(this); // В статический список для голоса/тестов.
            _netTransform = GetComponent<ClientNetworkTransform>(); _netAnimator = GetComponent<NetworkAnimator>(); _charController = GetComponent<CharacterController>();
            ConfigureFastPlayerTransform(); // v1.73: движение игрока идёт по нашему Unreliable-каналу 30 Гц (NetworkTransform не шлёт координаты 60 раз/с).
            if (_netAnimator != null) _netAnimator.AuthorityMode = NetworkAnimator.AuthorityModes.Owner; // v1.41: владелец-клиент шлёт анимацию.
            HookNetworkVariables(); // NetworkVariable callbacks (предмет/цвета/гибель).
            if (IsOwner) SetupOwner(); else { TryBuildRemote(); EnforceRemoteVisibility(); } // Владелец не показывает свой префаб; остальные видят удалённую модель (v1.62: принудительно видимую).
        }

        // v1.69: при смене сетевого родителя (например, вход пешком в броневик — прокси становится дочерним объекту кузова)
        // и при любой смене transform.parent принудительно возвращаем видимость и слой Default всем рендерерам удалённого игрока (!IsOwner).
        public override void OnNetworkObjectParentChanged(NetworkObject parentNetworkObject)
        {
            base.OnNetworkObjectParentChanged(parentNetworkObject);
            if (IsOwner || !_remoteBuilt) return; // Только удалённые игроки.
            EnforceRemoteVisibility(); // Все SkinnedMeshRenderer/MeshRenderer включены, слой Default.
            RefreshRemoteVisibility(); // Живой/ragdoll остаётся видимым.
        }

        void OnTransformParentChanged()
        {
            if (IsOwner || !_remoteBuilt) return; // Только удалённые игроки.
            EnforceRemoteVisibility(); // Вход/выход из зоны кузова броневика не скрывает модель.
            RefreshRemoteVisibility();
        }

        // v1.73: отключаем встроенную отправку/интерполяцию NetworkTransform у игрока — координаты/повороты идут
        // через PlayerSyncState (Unreliable, 30 Гц) с буфером 0.06 с; NetworkTransform оставлен только для совместимости/владельца.
        void ConfigureFastPlayerTransform()
        {
            if (_netTransform == null) return;
            _netTransform.SyncPositionX = false; _netTransform.SyncPositionY = false; _netTransform.SyncPositionZ = false;
            _netTransform.SyncRotAngleX = false; _netTransform.SyncRotAngleY = false; _netTransform.SyncRotAngleZ = false;
            _netTransform.SyncScaleX = false; _netTransform.SyncScaleY = false; _netTransform.SyncScaleZ = false;
            _netTransform.Interpolate = false;
            _netTransform.UseUnreliableDeltas = true; // Быстрый канал без подтверждений доставки.
        }

        public override void OnNetworkDespawn()
        {
            UnhookNetworkVariables();
            CoopNetwork.UnregisterProxy(this); // Убираем из списка.
            if (_voiceCapture != null) _voiceCapture.Shutdown(); // v1.07: отпускаем микрофон при выходе из сети.
            if (_voice != null) _voice.Clear(); // Останавливаем удалённый голосовой поток.
        }

        void HookNetworkVariables()
        {
            if (_netVarsHooked) return; _netVarsHooked = true;
            HandItemId.OnValueChanged += OnHandItemNetChanged;
            NicknameNet.OnValueChanged += OnNicknameNetChanged; // v1.63: плашка ника над головой.
            SuitHelmetColor.OnValueChanged += OnSuitColorNetChanged; SuitJacketColor.OnValueChanged += OnSuitColorNetChanged; SuitPantsColor.OnValueChanged += OnSuitColorNetChanged; SuitBootsColor.OnValueChanged += OnSuitColorNetChanged;
            IsDeadNet.OnValueChanged += OnDeadNetChanged;
            IsRagdollNet.OnValueChanged += OnRagdollNetChanged; RagdollImpulseNet.OnValueChanged += OnRagdollImpulseNetChanged; // v1.46: ragdoll-синхронизация.
            _netHandItem = HandItemId.Value.ToString(); // Начальное значение (может прийти синхронизацией при спавне).
            string initialNick = NicknameNet.Value.ToString(); if (!string.IsNullOrWhiteSpace(initialNick)) _remoteNickname = initialNick.Trim(); // v1.63: стартовый ник из NetworkVariable.
        }

        void UnhookNetworkVariables()
        {
            if (!_netVarsHooked) return; _netVarsHooked = false;
            HandItemId.OnValueChanged -= OnHandItemNetChanged;
            NicknameNet.OnValueChanged -= OnNicknameNetChanged;
            SuitHelmetColor.OnValueChanged -= OnSuitColorNetChanged; SuitJacketColor.OnValueChanged -= OnSuitColorNetChanged; SuitPantsColor.OnValueChanged -= OnSuitColorNetChanged; SuitBootsColor.OnValueChanged -= OnSuitColorNetChanged;
            IsDeadNet.OnValueChanged -= OnDeadNetChanged;
            IsRagdollNet.OnValueChanged -= OnRagdollNetChanged; RagdollImpulseNet.OnValueChanged -= OnRagdollImpulseNetChanged; // v1.46.
        }

        static FixedString64Bytes ToFixed64(string value)
        {
            FixedString64Bytes fs = default; if (!string.IsNullOrEmpty(value)) { try { fs = new FixedString64Bytes(value); } catch { fs = default; } } return fs;
        }

        void OnHandItemNetChanged(FixedString64Bytes previous, FixedString64Bytes next)
        {
            _netHandItem = next.ToString();
            if (IsOwner) return;
            ApplyNetworkHandVisual();
        }

        // v1.63: ник из NetworkVariable<FixedString64Bytes> — обновляем 3D-плашку над головой у всех, кроме владельца.
        void OnNicknameNetChanged(FixedString64Bytes previous, FixedString64Bytes next)
        {
            if (IsOwner) return; // Себе плашку не показываем.
            string nick = next.ToString(); if (string.IsNullOrWhiteSpace(nick)) return;
            _remoteNickname = nick.Trim();
            if (_body != null) _body.SetRemoteNickname(_remoteNickname);
        }

        void OnSuitColorNetChanged(float previous, float next)
        {
            if (IsOwner) return;
            ApplyNetworkSuitColors();
        }

        void OnDeadNetChanged(bool previous, bool next)
        {
            if (IsOwner) // v1.71: владелец тоже слушает OnValueChanged — при IsDead true→false воскрешаем себя локально.
            {
                if (previous && !next) HandleOwnerNetworkAlive(); // Сервер/сеть сообщили, что игрок жив — снимаем ragdoll/наблюдателя/баннер.
                return;
            }
            _remoteReviveOverride = false; // v1.65: пришло актуальное сетевое значение смерти — override снят.
            // v1.52: гибель теперь тоже ragdoll — тело остаётся видимым, пока им управляет физика.
            if (RemoteDead && IsRagdollNet.Value) BeginRemoteRagdoll(RagdollImpulseNet.Value);
            RefreshRemoteVisibility();
        }

        // v1.71: локальный владелец (IsOwner) получил сетевой сигнал «жив» — немедленно поднимаем своё тело и разблокируем управление.
        void HandleOwnerNetworkAlive()
        {
            if (!IsOwner) return;
            WorldBootstrap w = CoopNetwork.World != null ? CoopNetwork.World : _world; PlayerRig pl = w != null ? w.Player : null; if (pl == null) return;
            pl.ForceReviveFromNetwork(); // Идемпотентно: отключает ragdoll, включает Animator/CharacterController, скрывает наблюдателя/баннер/поражение, возвращает 1-й вид.
        }

        // v1.52: тело удалённого игрока видно, пока он жив ИЛИ пока его тело валяется в ragdoll (в т.ч. мёртвое).
        void RefreshRemoteVisibility()
        {
            if (_visualRoot == null) return; // Модель ещё не создана.
            bool ragdoll = _body != null && _body.Ragdoll != null && _body.Ragdoll.IsRagdoll; // Активен ли физический ragdoll.
            bool visible = _hasState && (!RemoteDead || ragdoll); // Мёртвое тело показываем только как ragdoll.
            if (_visualRoot.gameObject.activeSelf != visible) _visualRoot.gameObject.SetActive(visible); // Применяем.
        }

        // v1.46: удалённый игрок вошёл/вышел из ragdoll по NetworkVariable владельца.
        void OnRagdollNetChanged(bool previous, bool next)
        {
            if (IsOwner) // v1.71: владелец тоже слушает IsRagdollNet.OnValueChanged (true→false — принудительно завершаем ragdoll).
            {
                if (!next) HandleOwnerNetworkAlive(); // Если локально всё ещё лежим — встаём/воскрешаемся.
                return;
            }
            if (next) BeginRemoteRagdoll(RagdollImpulseNet.Value); else EndRemoteRagdoll(); // Запуск/остановка физической куклы у всех.
            RefreshRemoteVisibility(); // v1.52: мёртвое ragdoll-тело остаётся видимым.
        }

        // v1.46: импульс мог прийти отдельным пакетом — если флаг уже true, а ragdoll ещё не запущен, запускаем с актуальным импульсом.
        void OnRagdollImpulseNetChanged(Vector3 previous, Vector3 next)
        {
            if (IsOwner || !IsRagdollNet.Value) return; // Только удалённые и только при активном флаге.
            if (_body != null && _body.Ragdoll != null && !_body.Ragdoll.IsRagdoll) BeginRemoteRagdoll(next); // Догоняем запуск.
        }

        // v1.46: удалённое тело падает как тряпичная кукла (физика локальная, импульс — с машины владельца).
        void BeginRemoteRagdoll(Vector3 impulse)
        {
            if (IsOwner || !_remoteBuilt) return; // Только удалённая модель.
            if (_body == null) return; // Модель ещё не готова.
            if (_body.Ragdoll == null) _body.BindRagdoll(); // v1.46: страховка для тел, привязанных до появления компонента.
            if (_body.Ragdoll == null || _body.Ragdoll.IsRagdoll) return; // Нет контроллера/уже валяется.
            if (_visualRoot != null) _visualRoot.gameObject.SetActive(true); // Тело видно (v1.52: и у мёртвого игрока).
            _body.SetDrivingWheelIK(false, null, null); // IK руля не нужен.
            _body.SetFirstPerson(false); _body.SetEquipment(true, true, true, true, true); // Полный скафандр и шлем в 3-м лице.
            _body.ForceRemoteVisible(); // v1.62: ragdoll-тело напарника полностью видимо.
            if (_hand != null) _hand.enabled = false; // Предмет в руке теперь следует за костью предплечья.
            _body.Ragdoll.Enter(impulse); // Физика костей + импульс.
        }

        // v1.46: удалённый игрок встал — физика выключается, Animator снова в Idle/локомоции.
        void EndRemoteRagdoll()
        {
            if (_body != null && _body.Ragdoll != null && _body.Ragdoll.IsRagdoll) _body.Ragdoll.Exit(); // Возврат в стойку.
            if (_hand != null) _hand.enabled = true; // Рука снова анимируется.
            RefreshRemoteVisibility(); // v1.52: если игрок мёртв без ragdoll — тело скрыто.
        }

        // Владелец: локальный персонаж уже есть в мире (WorldBootstrap.Player) — сетевой префаб только шлёт его состояние.
        CoopVoiceCapture _voiceCapture; // Локальный захват микрофона владельца.
        public CoopVoiceCapture VoiceCapture => _voiceCapture; // Для тестов.
        void SetupOwner()
        {
            TryBindPrefabBody(true); // v1.41: используем тело из сетевого префаба (для NetworkAnimator); визуал владельца отключён — рисует локальный PlayerRig.
            DisableOwnerProxyVisual(); // Никаких камер/слушателей/рендереров у локального сетевого префаба (дубль локального тела не нужен).
            if (_body != null) { _body.SetNicknameVisible(false); if (_body.NicknameTag != null) _body.NicknameTag.gameObject.SetActive(false); } // v1.63: плашка ника скрыта только у самого себя (IsOwner).
            SyncOwnerNetworkVariables(true); // Сразу публикуем предмет/цвета/гибель в NetworkVariable.
            _sendTimer = 0f; _profileTimer = 0f; _vaultTimer = 0f; _lastSentVault = ""; _vaultAckPending = false; // Отправка с первого кадра (v1.12: профиль и инвентарь — сразу после готовности мира).
            _voiceCapture = gameObject.AddComponent<CoopVoiceCapture>(); _voiceCapture.Initialize(); // v1.07: захват микрофона строго в кооп-сессии (в одиночной игре компонент не создаётся; PTT/VAD/усиление читаются из настроек).
        }

        // Отключает чужие камеры и AudioListener (общее требование коопа: каждый управляет только своим персонажем).
        void DisableForeignCamerasAndListeners()
        {
            Camera[] cams = GetComponentsInChildren<Camera>(true); for (int i = 0; i < cams.Length; i++) if (cams[i] != null) cams[i].enabled = false; // Чужие камеры.
            AudioListener[] ls = GetComponentsInChildren<AudioListener>(true); for (int i = 0; i < ls.Length; i++) if (ls[i] != null) ls[i].enabled = false; // Чужие слушатели.
        }

        // Владелец: скрываем рендереры дублирующего сетевого префаба (своё тело рисует локальный PlayerRig с LocalHeadHidden только для своей камеры).
        void DisableOwnerProxyVisual()
        {
            if (!IsOwner) return; // v1.62: скрытие дублирующего визуала СТРОГО только у локального владельца (IsOwner); удалённых игроков никогда не выключаем.
            DisableForeignCamerasAndListeners();
            Renderer[] rs = GetComponentsInChildren<Renderer>(true); for (int i = 0; i < rs.Length; i++) if (rs[i] != null) rs[i].enabled = false; // Прячем дубль визуала префаба у владельца.
        }

        // v1.41: привязывает PlayerBody из CoopPlayer.prefab (NetworkBody под RemoteVisual) и восстанавливает ссылки после десериализации.
        bool TryBindPrefabBody(bool ownerProxy)
        {
            Transform vr = transform.Find("RemoteVisual"); if (vr == null) return false;
            PlayerBody body = vr.GetComponentInChildren<PlayerBody>(true); if (body == null) return false;
            if (_prefabBodyBound && _body == body) { if (!ownerProxy) { _body.SetRemoteVisibleOnly(true); _body.ForceRemoteVisible(); EnsureRemoteRenderersEnabled(); } return true; } // v1.67: повторный вызов — снова гарантируем видимость удалённого тела.
            _visualRoot = vr; _body = body; _body.gameObject.SetActive(true);
            if (!ownerProxy) _body.SetRemoteVisibleOnly(true); // v1.67: до RebindExisting — удалённому телу не нужен служебный дубль 1-го лица.
            _body.RebindExisting(false);
            if (_body.AnimatorComponent != null && _body.AnimatorComponent.runtimeAnimatorController == null) _body.AnimatorComponent.runtimeAnimatorController = Resources.Load<RuntimeAnimatorController>("Prototype/Anim/PlayerLocomotion");
            if (!ownerProxy) _body.SetRemoteVisibleOnly(true); // v1.63: удалённое тело (!IsOwner) никогда не переключается в 1-й вид/ShadowsOnly.
            _body.SetWorld(_world); _body.SetFirstPerson(false); // Удалённые игроки всегда в 3-м лице: голова/шлем и весь меш включены.
            _body.SetEquipment(true, true, true, true, true);
            _prefabBodyBound = true;
            if (!ownerProxy) { _body.ForceRemoteVisible(); EnsureRemoteRenderersEnabled(); } // v1.62/v1.63: жёстко возвращаем видимость мешей удалённому телу.
            return true;
        }

        // v1.62: удалённый игрок (!IsOwner) — все меши космонавта включены, обычный видимый режим и слой Default (без LocalHeadHidden).
        void EnsureRemoteRenderersEnabled()
        {
            if (IsOwner) return; // Только удалённые игроки; владелец рисует себя локальным PlayerRig.
            if (_body != null) _body.ForceRemoteVisible(); // Основное тело: SuitBody/Helmet/руки/ноги/ботинки/рюкзак.
            if (_visualRoot == null) return; // Модель ещё не создана.
            Renderer[] rs = _visualRoot.GetComponentsInChildren<Renderer>(true); // Все рендереры удалённой модели.
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i]; if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue; // Только геометрия.
                if (r.gameObject.name == "SuitBodyFirstPerson") { r.enabled = false; continue; } // Служебный SMR 1-го лица в 3-м лице выключен (у удалённого тела не создаётся).
                if (!r.gameObject.activeSelf) r.gameObject.SetActive(true); // v1.67: GameObject меша обязательно активен (activeSelf = true), в т.ч. на Хосте для Клиента.
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true; // v1.67: скин не отсекается по сбитым Bounds.
                r.enabled = true; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; r.receiveShadows = true; r.gameObject.layer = 0; // Видимая отрисовка на слое Default (не LocalHeadHidden).
            }
            if (_hand != null && _hand.HeldModel != null) { Renderer[] hr = _hand.HeldModel.GetComponentsInChildren<Renderer>(true); for (int i = 0; i < hr.Length; i++) if (hr[i] != null) { hr[i].enabled = true; hr[i].gameObject.layer = 0; } } // Инструмент в руке напарника тоже видим.
        }

        // v1.62: вызывается в OnNetworkSpawn() и каждом Update() для !IsOwner — гарантирует, что удалённый скафандр никогда не останется невидимым.
        void EnforceRemoteVisibility()
        {
            if (IsOwner) return; // Строго ограничено: никакого скрытия у удалённых игроков (IsOwner, не IsServer/IsHost).
            if (!_remoteBuilt) { _world = _world != null ? _world : CoopNetwork.World; if (_world != null) TryBuildRemote(); } // v1.63: догоняем сборку модели, если мир появился позже спавна (включая хост для клиента).
            if (_body != null) { if (!_body.gameObject.activeSelf) _body.gameObject.SetActive(true); _body.ForceRemoteVisible(); } // Принудительно включаем все SkinnedMeshRenderer/MeshRenderer и снимаем ShadowsOnly/LocalHeadHidden.
            EnsureRemoteRenderersEnabled(); // Слой Default + видимость рендереров контейнера RemoteVisual (работает и для IsServer && !IsOwner).
            RefreshRemoteVisibility(); // Живой напарник видим (мёртвый — только ragdoll).
        }

        public void TryBuildRemote()
        {
            if (IsOwner || _remoteBuilt) return; // Только удалённый и один раз.
            _world = _world != null ? _world : CoopNetwork.World; if (_world == null) return; // Ждём загрузки мира.
            DisableForeignCamerasAndListeners(); // Камеры/слушатели удалённого префаба не нужны; рендереры скафандра остаются включёнными.
            bool prefabBody = TryBindPrefabBody(false); // v1.41: видимое тело скафандра уже в префабе (SkinnedMeshRenderer/MeshRenderer включены).
            if (!prefabBody) // Фолбэк для старых префабов без тела.
            {
                _visualRoot = new GameObject("RemoteVisual").transform; _visualRoot.SetParent(transform, false); // Контейнер модели.
                _body = PlayerBody.Create(_visualRoot, "RemoteBody", false); // Полная 3D-модель персонажа (без камеры/слушателя).
                _body.SetRemoteVisibleOnly(true); // v1.63: удалённое тело никогда не уходит в 1-й вид/ShadowsOnly.
                _body.SetWorld(_world); _body.SetFirstPerson(false); // Вид от третьего лица (голова/шлем видны).
                _body.SetEquipment(true, true, true, true, true); // Стартовая экипировка до первого снимка.
            }
            _hand = HandItemVisualizer.CreateRemote(_body, ""); // Предмет в правой руке (третье лицо).
            _voice = gameObject.AddComponent<CoopVoiceChat>(); _voice.InitializeRemote(); // Голосовой источник в группе VoiceChat.
            if (_visualRoot != null) _visualRoot.gameObject.SetActive(false); // Покажем после первого состояния.
            _remoteBuilt = true; // Готово.
            if (!string.IsNullOrEmpty(_pendingProfile)) ApplyRemoteProfile(_pendingProfile); // Профиль, пришедший раньше модели.
            ApplyNetworkVariablesToVisual(); // v1.41: цвета скафандра/предмет/гибель из NetworkVariable.
            EnforceRemoteVisibility(); // v1.62: удалённая модель сразу полностью видима (все меши, слой Default, без LocalHeadHidden).
        }

        void SyncOwnerNetworkVariables(bool force = false)
        {
            if (!IsOwner) return;
            PlayerRig p = CoopNetwork.World != null ? CoopNetwork.World.Player : null;
            if (p != null)
            {
                string item = p.HandItems != null ? (p.HandItems.CurrentItemId ?? "") : "";
                FixedString64Bytes fs = ToFixed64(item);
                if (force || HandItemId.Value.ToString() != item) HandItemId.Value = fs;
                if (force || IsDeadNet.Value != p.IsDead) IsDeadNet.Value = p.IsDead;
                if (p.IsRagdoll) { if ((RagdollImpulseNet.Value - p.RagdollImpulse).sqrMagnitude > 0.01f) RagdollImpulseNet.Value = p.RagdollImpulse; } // v1.46: импульс до флага.
                if (force || IsRagdollNet.Value != p.IsRagdoll) IsRagdollNet.Value = p.IsRagdoll; // v1.46: NetworkVariable<bool> ragdoll.
            }
            CharacterProfile prof = CharacterProfile.Current;
            if (prof != null)
            {
                FixedString64Bytes nickFixed = ToFixed64(prof.nickname); // v1.63: ник в NetworkVariable для плашки над головой.
                if (force || !NicknameNet.Value.Equals(nickFixed)) NicknameNet.Value = nickFixed;
                if (force || Mathf.Abs(SuitHelmetColor.Value - prof.helmetColor) > 0.0005f) SuitHelmetColor.Value = prof.helmetColor;
                if (force || Mathf.Abs(SuitJacketColor.Value - prof.jacketColor) > 0.0005f) SuitJacketColor.Value = prof.jacketColor;
                if (force || Mathf.Abs(SuitPantsColor.Value - prof.pantsColor) > 0.0005f) SuitPantsColor.Value = prof.pantsColor;
                if (force || Mathf.Abs(SuitBootsColor.Value - prof.bootsColor) > 0.0005f) SuitBootsColor.Value = prof.bootsColor;
            }
        }

        void ApplySuitColorsToProfile(CharacterProfile p)
        {
            if (p == null) return;
            p.helmetColor = SuitHelmetColor.Value; p.jacketColor = SuitJacketColor.Value; p.pantsColor = SuitPantsColor.Value; p.bootsColor = SuitBootsColor.Value;
        }

        void ApplyNetworkSuitColors()
        {
            if (IsOwner || _body == null) return;
            if (_remoteProfile == null) _remoteProfile = new CharacterProfile { nickname = _remoteNickname };
            ApplySuitColorsToProfile(_remoteProfile);
            _body.ApplyProfile(_remoteProfile, true);
            _body.SetRemoteNickname(_remoteNickname); // v1.63: плашка ника остаётся на месте.
            _body.ForceRemoteVisible(); // v1.62: обновление цветов не должно скрывать меш скафандра.
        }

        void ApplyNetworkHandVisual()
        {
            if (IsOwner || _hand == null || string.IsNullOrEmpty(_netHandItem)) return;
            int eq = _lastHandEquip < 0 ? 0 : _lastHandEquip; int use = _lastHandUse < 0 ? 0 : _lastHandUse; int hp = _lastHandHoldPose < 0 ? -1 : _lastHandHoldPose;
            _hand.ApplyNetworkEquip(_netHandItem, eq, use, hp);
        }

        void ApplyNetworkVariablesToVisual()
        {
            if (IsOwner) return;
            if (_body != null)
            {
                string netNick = NicknameNet.Value.ToString(); if (!string.IsNullOrWhiteSpace(netNick)) _remoteNickname = netNick.Trim();
                if (_remoteProfile == null) _remoteProfile = new CharacterProfile { nickname = _remoteNickname };
                _remoteProfile.nickname = _remoteNickname; ApplySuitColorsToProfile(_remoteProfile); _body.ApplyProfile(_remoteProfile, true); _body.SetRemoteNickname(_remoteNickname);
            }
            ApplyNetworkHandVisual();
            if (IsRagdollNet.Value) BeginRemoteRagdoll(RagdollImpulseNet.Value); // v1.46/v1.52: поздний вход/спавн — если игрок уже валяется (в т.ч. мёртв), запускаем куклу.
            else EndRemoteRagdoll(); // Иначе гарантированно в стойке.
            RefreshRemoteVisibility(); // v1.52: тело видно, если игрок жив или валяется в ragdoll.
            EnforceRemoteVisibility(); // v1.62: после применения профиля/состояния снова гарантируем видимость всех мешей.
        }

        // Владелец каждый тик шлёт своё состояние и (редко) профиль.
        void Update()
        {
            if (!IsOwner) { EnforceRemoteVisibility(); UpdateRemote(); return; } // v1.62: удалённые игроки всегда полностью видимы + интерполируются/анимируются.
            if (CoopNetwork.World == null || CoopNetwork.World.Player == null) return; // Мир ещё не готов.
            if (NetworkManager == null || !NetworkManager.IsListening) return; // Сеть не активна.
            PlayerRig localPlayer = CoopNetwork.World.Player;
            if (_world == null) { _world = CoopNetwork.World; if (_body != null) _body.SetWorld(_world); }
            SyncOwnerNetworkVariables(); // v1.41: HandItemId/цвета скафандра/гибель в NetworkVariable.
            DriveOwnerProxy(localPlayer); // NetworkTransform (вне фургона) + NetworkAnimator (анимации) от владельца.
            float udt = Time.unscaledDeltaTime; // Реальное время.
            _sendTimer -= udt; if (_sendTimer <= 0f) { _sendTimer = SendInterval; SubmitStateServerRpc(CaptureLocalState(localPlayer, CoopNetwork.World)); } // Состояние.
            _runStatsTimer -= udt; // v1.25: раз в секунду отправляем хосту свой вклад (кристаллы/пробы) для итогового окна.
            if (_runStatsTimer <= 0f && CoopNetwork.Session != null)
            {
                _runStatsTimer = 1f; WorldBootstrap rw = CoopNetwork.World;
                if (rw != null && rw.Player != null) { rw.RefreshQuotaCounts(); CoopNetwork.Session.SubmitRunStatsServerRpc(rw.LocalPlayerName, Mathf.Max(rw.RunCollectedCrystals, rw.QuotaCrystalCount), Mathf.Max(rw.RunCollectedSamples, rw.QuotaSampleCount)); }
            }
            _profileTimer -= udt; if (_profileTimer <= 0f) // Профиль (ник, внешность, одежда) — для удалённых моделей.
            {
                _profileTimer = ProfileInterval; string json = JsonUtility.ToJson(CharacterProfile.Current); // JSON профиля.
                if (json != _lastSentProfile) { _lastSentProfile = json; SubmitProfileServerRpc(json); } // Отправляем при изменении/для поздних клиентов.
            }
            // v1.12: снимок инвентаря/экипировки владельца → хосту (для save_coop.json и восстановления при повторном входе).
            _vaultTimer -= udt;
            if (_vaultTimer <= 0f && CoopNetwork.Session != null) // Пора отправить (интервал 1.5 с или сразу после восстановления от хоста).
            {
                _vaultTimer = 1.5f; Inventory inv = CoopNetwork.World.Player.Inventory; // Инвентарь локального игрока.
                if (inv != null)
                {
                    bool ack = _vaultAckPending || CoopNetwork.Session.ConsumeLocalVaultAck(); // Подтверждение применения restore (host ждёт ack, чтобы обновлять ростер).
                    string vj = JsonUtility.ToJson(SaveSystem.CaptureVault(inv, CharacterProfile.Current)); // Профиль (profileId/никнейм) + рюкзак + быстрые слоты + экипировка.
                    if (ack || vj != _lastSentVault) { _lastSentVault = vj; _vaultAckPending = false; CoopNetwork.Session.SubmitVaultServerRpc(vj, ack); } // Шлём при изменении/подтверждении.
                }
            }
        }

        // v1.41: владелец двигает свой сетевой префаб (NetworkTransform) и Animator тела (NetworkAnimator), чтобы все видели позицию/анимацию.
        void DriveOwnerProxy(PlayerRig p)
        {
            if (p == null) return;
            bool inVan = p.Mode != PlayerMode.OnFoot; bool inVehicle = p.IsInVehicle; // v1.68: в кресле/фургоне NetworkTransform и CharacterController отключены.
            if (_charController == null) _charController = GetComponent<CharacterController>(); // Контроллер персонажа (если есть).
            if (_netTransform != null) { bool want = !inVan; if (_netTransform.enabled != want) _netTransform.enabled = want; } // В фургоне/кресле позицию ведёт локальная привязка к якорю/van-space, вне — NetworkTransform.
            if (_charController != null) { bool wantCc = !inVan; if (_charController.enabled != wantCc) _charController.enabled = wantCc; } // CharacterController временно отключён в кресле/фургоне.
            if (inVehicle && transform.parent != null) transform.SetParent(null, true); // Прокси владельца в кресле не тащим по мировым координатам.
            if (!inVan && _netTransform != null) { if (transform.parent != null) transform.SetParent(null, true); transform.position = p.transform.position; transform.rotation = p.transform.rotation; }
            if (_body != null)
            {
                bool seated = p.PassengerSeated;
                bool jump = false, land = false;
                if (_ownerAnimLastJump < 0) { _ownerAnimLastJump = p.JumpCount; _ownerAnimLastLand = p.LandCount; }
                else { if (p.JumpCount > _ownerAnimLastJump) { jump = true; _ownerAnimLastJump = p.JumpCount; } if (p.LandCount > _ownerAnimLastLand) { land = true; _ownerAnimLastLand = p.LandCount; } }
                float vx = p.Body != null ? p.Body.LastVelocityX : 0f; float vz = p.Body != null ? p.Body.LastVelocityZ : 0f; float sp = seated ? 0f : p.MoveSpeed;
                _body.AnimateLocomotion(seated ? 0f : vx, seated ? 0f : vz, sp, p.IsGrounded, p.IsSprinting, jump, land, Time.deltaTime, seated, sp);
            }
        }

        PlayerSyncState CaptureLocalState(PlayerRig p, WorldBootstrap world)
        {
            PlayerSyncState s = new PlayerSyncState(); // Состояние.
            bool inVan = p.Mode != PlayerMode.OnFoot; // В фургоне/за рулём?
            s.flags = (byte)((inVan ? 1 : 0) | (p.IsGrounded ? 2 : 0) | (p.IsSprinting ? 4 : 0) | (p.PassengerSeated ? 8 : 0) | (p.Mode == PlayerMode.Driving ? 16 : 0) | (p.IsDead ? 32 : 0)); // Флаги (v1.15: бит 32 — окончательная гибель).
            s.worldPos = p.transform.position; s.worldRot = p.transform.rotation; // Мир.
            if (inVan && world.Van != null) { s.vanLocalPos = world.Van.transform.InverseTransformPoint(p.transform.position); s.vanLocalRot = Quaternion.Inverse(world.Van.transform.rotation) * p.transform.rotation; } // Локально в фургоне (Parent Space).
            s.velocityX = p.IsSeated ? 0f : (p.Body != null ? p.Body.LastVelocityX : 0f); s.velocityZ = p.IsSeated ? 0f : (p.Body != null ? p.Body.LastVelocityZ : 0f); s.speed = p.IsSeated ? 0f : p.MoveSpeed; // Анимация (v0.95: в кресле скорость 0, только Seated).
            s.jumpCounter = p.JumpCount; s.landCounter = p.LandCount; // Прыжок/приземление.
            s.stepCounter = p.Footsteps != null ? p.Footsteps.StepCount : 0; s.surface = p.Footsteps != null ? (byte)p.Footsteps.LastSurface : (byte)SurfaceType.Regolith; // 3D-шаги.
            s.handUseCounter = p.HandItems != null ? p.HandItems.UseCounter : 0; string item = p.HandItems != null ? p.HandItems.CurrentItemId : ""; // Предмет в руках.
            s.handEquipCounter = p.HandItems != null ? p.HandItems.EquipCounter : 0; // v0.35: счётчик переключения/доставания из-за спины.
            s.handHoldPose = p.HandItems != null ? (byte)p.HandItems.HoldPose : (byte)0; // v1.19: HoldPoseType для синхронизации позы кисти/пальцев.
            FixedString64Bytes fs = default; if (!string.IsNullOrEmpty(item)) { try { fs = new FixedString64Bytes(item); } catch { fs = default; } } s.handItemId = fs; // id предмета.
            int mask = 0; if (p.Inventory != null) for (int i = 0; i < EquipmentRules.SlotCount; i++) if (p.Inventory.EquippedId(i) != null) mask |= 1 << i; // v1.38: 2 слота экипировки (шлем, рюкзак).
            s.equipmentMask = mask; // Маска.
            return s; // Готово.
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)] public void SubmitStateServerRpc(PlayerSyncState state)
        {
            if (!IsServer) return; // Только сервер принимает.
            ApplyStateClientRpc(state); // v1.73: реле всем по быстрому Unreliable-каналу; следующий снимок через 33 мс повторит актуальные координаты.
        }

        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)] public void ApplyStateClientRpc(PlayerSyncState state)
        {
            if (IsOwner) return; // Свой персонаж управляется локально.
            _world = _world != null ? _world : CoopNetwork.World; if (_world == null) return; // Ждём мир.
            if (!_remoteBuilt) TryBuildRemote(); if (!_remoteBuilt) return; // Строим модель.
            ApplyRemoteState(state); // Применяем.
        }

        [Rpc(SendTo.Server)] public void SubmitProfileServerRpc(string json)
        {
            if (!IsServer || string.IsNullOrEmpty(json)) return; // Только сервер.
            if (CoopNetwork.Session != null) CoopNetwork.Session.OnClientProfileReceived(OwnerClientId, json); // v1.12: хост сопоставляет profileId/никнейм с save_coop.json и восстанавливает другу рюкзак/экипировку (или выдаёт стартовый набор).
            ApplyProfileClientRpc(json); // Реле всем (внешность/ник для удалённой модели).
        }

        [Rpc(SendTo.ClientsAndHost)] public void ApplyProfileClientRpc(string json)
        {
            if (IsOwner || string.IsNullOrEmpty(json)) return; // Владельцу свой профиль не нужен.
            if (!_remoteBuilt) { _pendingProfile = json; return; } // Модель ещё не построена — запомним.
            ApplyRemoteProfile(json); // Применяем внешность/ник.
        }

        void ApplyRemoteProfile(string json)
        {
            try // Профиль может быть от старой версии — не падаем.
            {
                CharacterProfile p = JsonUtility.FromJson<CharacterProfile>(json); if (p == null) return; p.Sanitize(); // Разбор.
                string netNick = NicknameNet.Value.ToString(); // v1.63: приоритет у NetworkVariable<FixedString64Bytes>.
                _remoteNickname = !string.IsNullOrWhiteSpace(netNick) ? netNick.Trim() : (string.IsNullOrWhiteSpace(p.nickname) ? "Напарник" : p.nickname.Trim()); // v1.15: ник для плашки наблюдателя.
                _remoteProfile = p; _remoteProfile.nickname = _remoteNickname; ApplySuitColorsToProfile(_remoteProfile); // v1.41: цвета скафандра приоритетно из NetworkVariable.
                if (_body != null) { _body.ApplyProfile(_remoteProfile, true); _body.SetRemoteNickname(_remoteNickname); } // Внешность, одежда и 3D-ник над головой.
            }
            catch { /* Игнорируем повреждённый JSON. */ }
        }

        public void ApplyRemoteState(PlayerSyncState s)
        {
            _remoteDeadState = s.Dead; // v1.15/v1.41: жив ли удалённый напарник (плюс IsDeadNet NetworkVariable).
            _inVanSpace = s.InVanSpace; // v1.42: в салоне/за рулём (для авто-двери).
            bool inVan = s.InVanSpace && _world.Van != null; // Локальные координаты фургона (Parent Space).
            if (_charController == null) _charController = GetComponent<CharacterController>(); // v1.68: контроллер прокси.
            if (_netTransform != null) { bool want = !inVan; if (_netTransform.enabled != want) _netTransform.enabled = want; } // v1.41/v1.68: в фургоне/кресле NetworkTransform отключён.
            if (_charController != null) { bool wantCc = !inVan; if (_charController.enabled != wantCc) _charController.enabled = wantCc; } // CharacterController отключён в фургоне/кресле.
            if (inVan) // Привязка к платформе-фургону: позиция/поворот в локальных координатах кузова.
            {
                Transform van = _world.Van.transform; // Трансформ броневика.
                Transform seatAnchor = null; Vector3 seatLocal = Vector3.zero; // v1.68: якорь кресла для сидящего (водитель/пассажир).
                if (s.Driving && _world.Van.DriverSeatAnchor != null) { seatAnchor = _world.Van.DriverSeatAnchor; seatLocal = new Vector3(0f, PlayerRig.DriverRootY - VanRig.DriverSeatAnchorLocalPosition.y, 0f); }
                else if (s.Seated && _world.Van.PassengerSeatAnchor != null) { seatAnchor = _world.Van.PassengerSeatAnchor; seatLocal = new Vector3(0f, -PlayerRig.VanEyeHeight, 0f); }
                if (seatAnchor != null) // Жёсткая локальная привязка к якорю кресла внутри броневика — без мирового рассинхрона.
                {
                    if (transform.parent != seatAnchor) transform.SetParent(seatAnchor, false); // Родитель — якорь кресла.
                    transform.localPosition = seatLocal; transform.localRotation = Quaternion.identity; _remoteSeatAttached = true; // Точная локальная поза.
                    _targetVanLocalPos = seatLocal; _targetVanLocalRot = Quaternion.identity;
                }
                else // Стоит в салоне (не в кресле) — локальные координаты кузова с плавной интерполяцией.
                {
                    _remoteSeatAttached = false; bool entering = transform.parent != van; // Переход с поверхности в салон.
                    if (entering) transform.SetParent(van, false); // Привязываем к движущейся платформе (не дёргается при езде).
                    _targetVanLocalPos = s.vanLocalPos; _targetVanLocalRot = s.vanLocalRot; // Локальные цели.
                    if (entering || !_hasState || (transform.localPosition - _targetVanLocalPos).sqrMagnitude > 25f) { transform.localPosition = _targetVanLocalPos; transform.localRotation = _targetVanLocalRot; } // Вход в салон/первый кадр/телепорт — мгновенно в локальных координатах.
                }
            }
            else // Мировые координаты (вышел из машины на поверхность).
            {
                _remoteSeatAttached = false; // v1.68: сброс привязки к креслу.
                bool leaving = transform.parent != null; // Переход из салона на поверхность.
                if (leaving) transform.SetParent(null, true); // Отвязываем от фургона/якоря кресла.
                _targetWorldPos = s.worldPos; _targetWorldRot = s.worldRot; // Мировые цели.
                if (leaving || !_hasState || (transform.position - _targetWorldPos).sqrMagnitude > 144f) { transform.position = _targetWorldPos; transform.rotation = _targetWorldRot; } // Выход на поверхность/первый кадр/дальний телепорт — мгновенно.
            }
            // Анимация/экипировка/предмет.
            _velX = s.velocityX; _velZ = s.velocityZ; _speed = s.speed; _grounded = s.Grounded; _sprint = s.Sprint; _seated = s.Seated || s.Driving; _remoteDriving = s.Driving; // Параметры Blend Tree + v0.95 Seated (+ v1.22: водитель).
            if (s.equipmentMask != _equipmentMask && _body != null) // v1.38: шлем и рюкзак; скафандр всегда надет.
            {
                _equipmentMask = s.equipmentMask; // Запоминаем.
                _body.SetEquipment(true, true, true, true, (_equipmentMask & 2) != 0 || (_equipmentMask & 16) != 0); // Совместимость со старым битом рюкзака (16).
            }
            string netHand = HandItemId.Value.ToString(); string stateHand = s.handItemId.ToString(); string chosenHand = !string.IsNullOrEmpty(netHand) ? netHand : stateHand; // v1.41: текущий предмет из NetworkVariable (фолбэк — снимок состояния).
            FixedString64Bytes chosenFixed = ToFixed64(chosenHand); // Канонический id для сравнения.
            if (s.handEquipCounter != _lastHandEquip || s.handUseCounter != _lastHandUse || _lastHandHoldPose != s.handHoldPose || !chosenFixed.Equals(_handItemFixed)) // v0.35/v1.19: предмет/анимация с пояса/использование/HoldPoseType.
            {
                _lastHandEquip = s.handEquipCounter; _lastHandUse = s.handUseCounter; _lastHandHoldPose = s.handHoldPose; _handItemFixed = chosenFixed; _handItem = chosenHand; // Запоминаем.
                if (_hand != null) _hand.ApplyNetworkEquip(_handItem, s.handEquipCounter, s.handUseCounter, s.handHoldPose); // Та же анимация с пояса и поза хвата под HoldPoseType (Radmin VPN).
            }
            if (_lastJump < 0) _lastJump = s.jumpCounter; if (_lastLand < 0) _lastLand = s.landCounter; if (_lastStep < 0) _lastStep = s.stepCounter; // Первичная инициализация счётчиков.
            if (s.jumpCounter > _lastJump) { _pendingJump = true; _lastJump = s.jumpCounter; } // Прыжок.
            if (s.landCounter > _lastLand) { _pendingLand = true; _lastLand = s.landCounter; if (_body != null) FootstepSystem.PlayRemoteLanding(_visualRoot != null ? _visualRoot : transform, (SurfaceType)s.surface); } // Приземление + 3D-звук.
            if (s.stepCounter > _lastStep) // Новые шаги — 3D-звук по поверхности.
            {
                int n = Mathf.Min(3, s.stepCounter - _lastStep); _lastStep = s.stepCounter; // Сколько шагов (защита от пачки после лага).
                for (int i = 0; i < n; i++) FootstepSystem.PlayRemoteFootstep(transform, (SurfaceType)s.surface, s.Sprint); // 3D-шаг (spatialBlend=1, группа SFX).
            }
            if (_visualRoot != null) _visualRoot.position = transform.position; // Синхронизация корня визуала.
            if (!_hasState) _hasState = true; // Первое состояние получено.
            RefreshRemoteVisibility(); // v1.15/v1.52: живого показываем; мёртвого — только пока валяется ragdoll.
            EnforceRemoteVisibility(); // v1.69: после применения состояния/привязки к кузову модель удалённого игрока (!IsOwner) гарантированно видима на слое Default.
        }

        // v1.72: урон от падения по RPC от сервера. На ПК владельца — локально (ApplyFallImpactLocal + ForceSync), у остальных — синхронный ragdoll/смерть прокси.
        public void ApplyFallImpactFromNetwork(int damage, bool triggerRagdoll, bool fatal)
        {
            if (IsOwner) // Владелец применяет к локальному PlayerRig.
            {
                WorldBootstrap w = CoopNetwork.World != null ? CoopNetwork.World : _world; PlayerRig pl = w != null ? w.Player : null;
                if (pl != null) { pl.ApplyFallImpactLocal(damage, triggerRagdoll, fatal); ForceSyncOwnerState(); } // Локальный урон/ragdoll/смерть + публикация IsDeadNet/IsRagdollNet.
                return;
            }
            ApplyRemoteFallImpact(triggerRagdoll, fatal); // Остальные видят ragdoll/смерть синхронно.
        }

        // v1.72: синхронный ragdoll/смерть удалённого прокси от урона падения (без локальной физики у наблюдателя).
        public void ApplyRemoteFallImpact(bool triggerRagdoll, bool fatal)
        {
            if (IsOwner) return; // Владелец обрабатывает себя сам.
            if (fatal) { _remoteDeadState = true; _remoteReviveOverride = false; } // Смертельное падение — помечаем мёртвым до прихода IsDeadNet.
            if (!triggerRagdoll && !fatal) return; // Без ragdoll/смерти ничего не делаем.
            if (_body == null) return; // Тело ещё не готово.
            if (_body.Ragdoll == null) _body.BindRagdoll(); // Страховка.
            if (_body.Ragdoll != null && !_body.Ragdoll.IsRagdoll) // Ещё не лежит — запускаем ragdoll синхронно у всех.
            {
                Vector3 up = _body.transform.up; Vector3 impulse = -up * 4.5f + _body.transform.forward * 0.4f; // Импульс падения вниз.
                if (_visualRoot != null) _visualRoot.gameObject.SetActive(true);
                BeginRemoteRagdoll(impulse); // Физика ragdoll + 3-й вид; у владельца подъём на Пробел через 2.0 с.
            }
            if (fatal) _remoteDeadState = true;
            RefreshRemoteVisibility();
        }

        // v1.65: принудительная публикация состояния владельца сразу после локального воскрешения (IsDeadNet/IsRagdollNet = false).
        public void ForceSyncOwnerState()
        {
            if (!IsOwner) return; SyncOwnerNetworkVariables(true);
        }

        // v1.65: точка подъёма удалённого тела (Raycast к земле в точке таза Hips) для мгновенного воскрешения прокси у всех.
        public bool TryGetRevivePose(out Vector3 pos, out Quaternion rot)
        {
            pos = transform.position; rot = transform.rotation;
            Vector3 hips = _body != null && _body.Ragdoll != null && _body.Ragdoll.IsRagdoll ? _body.Ragdoll.HipsPosition : transform.position; // Текущая точка тела.
            WorldBootstrap world = _world != null ? _world : CoopNetwork.World;
            Vector3 up = world != null && world.Planet != null ? LunarMath.Up(hips, world.Planet.Center) : Vector3.up; // Нормаль планеты.
            int groundMask = (1 << Layers.Terrain) | (1 << Layers.Step) | (1 << Layers.Van) | (1 << Layers.Prop) | (1 << Layers.WheelBody); // Твёрдые поверхности под телом.
            if (Physics.Raycast(hips + up * 1.5f, -up, out RaycastHit hit, 9f, groundMask, QueryTriggerInteraction.Ignore)) pos = hit.point + up * 0.04f; // На землю/пол.
            else if (world != null && world.Planet != null) pos = new Vector3(hips.x, Mathf.Max(hips.y, world.Planet.SurfaceHeight(hips.x, hips.z) + 0.04f), hips.z); // Фолбэк — высота рельефа.
            else pos = hips;
            Vector3 fwd = LunarMath.Tangent(transform.forward, up); if (fwd.sqrMagnitude < 0.001f) fwd = LunarMath.Tangent(Vector3.forward, up); if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward; // Взгляд вперёд.
            rot = Quaternion.LookRotation(fwd.normalized, up); return true;
        }

        // v1.65: синхронное воскрешение удалённого прокси на всех машинах (вызывается по ReviveClientRpc): тело встаёт в точке подъёма, ragdoll выключается.
        public void ApplyRemoteRevive(Vector3 pos, Quaternion rot)
        {
            if (IsOwner) return; // Владелец воскрешает своё локальное тело сам (PlayerRig.ReviveFromCoop).
            _remoteReviveOverride = true; _remoteDeadState = false; _hasState = true; // Живой, без мигания до прихода NetworkVariable false.
            transform.position = pos; transform.rotation = rot; // Корень прокси — в точке подъёма на земле.
            if (_visualRoot != null) { _visualRoot.position = pos; _visualRoot.gameObject.SetActive(true); } // Видимый контейнер на месте.
            if (_body != null)
            {
                if (_body.Ragdoll != null && _body.Ragdoll.IsRagdoll) _body.Ragdoll.Exit(); // Кости isKinematic = true, коллайдеры выкл., Animator вкл.
                _body.gameObject.SetActive(true); _body.SetRagdollActive(false); _body.ForceRemoteVisible(); // Видимый полный скафандр.
            }
            if (_hand != null) _hand.enabled = true; // Предмет в руке снова анимируется.
            RefreshRemoteVisibility(); // Показываем тело (RemoteDead теперь false).
        }

        // Удалённый игрок: плавная интерполяция в мирском или локальном пространстве фургона + анимация.
        void UpdateRemote()
        {
            if (!_remoteBuilt) { _world = _world != null ? _world : CoopNetwork.World; if (!IsOwner && _world != null) TryBuildRemote(); return; } // Ждём мир.
            if (!_hasState || _world == null) return; // Нет данных.
            if (_body != null && _body.Ragdoll != null && _body.Ragdoll.IsRagdoll) { _pendingJump = false; _pendingLand = false; return; } // v1.46: физикой тела управляет RagdollController (не трогаем корень/Animator).
            float dt = Time.deltaTime; if (dt <= 0f) return; // Пауза.
            if (_remoteSeatAttached && transform.parent != null) // v1.68: сидит в кресле — жёстко привязан к якорю кресла (движется строго с кузовом).
            {
                // Позиция/поворот полностью задаются локальной привязкой к якорю кресла — ничего не интерполируем отдельно от броневика.
            }
            else if (transform.parent != null) // Внутри фургона (стоя): локальная интерполяция (кузов движется быстро — прокси едет вместе с ним без дёрганья).
            {
                float k = 1f - Mathf.Exp(-18f * dt); // Плавность.
                transform.localPosition = Vector3.Lerp(transform.localPosition, _targetVanLocalPos, k); transform.localRotation = Quaternion.Slerp(transform.localRotation, _targetVanLocalRot, k); // Локальные координаты.
            }
            else // v1.73: на поверхности — плавная интерполяция по снимкам PlayerSyncState (буфер 0.06 с, 30 Гц Unreliable).
            {
                float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, RemoteInterpolationDelay)); // Плавность ~0.06 с.
                transform.position = Vector3.Lerp(transform.position, _targetWorldPos, k); transform.rotation = Quaternion.Slerp(transform.rotation, _targetWorldRot, k); // Мировые координаты.
            }
            // v1.41: при включённом ClientNetworkTransform позицию/поворот вне фургона интерполирует сам NetworkTransform.
            if (_body != null)
            {
                VanRig van = _world != null ? _world.Van : null; // Фургон мира (для точек хвата на руле).
                if (_remoteDriving && van != null && van.LeftHandGrip != null && van.RightHandGrip != null) // v1.22: напарник за рулём — настоящие руки космонавта держат руль.
                {
                    if (_remoteSeatAttached) { _body.transform.localPosition = new Vector3(0f, PlayerRig.SeatedBodyRootLocal.y - PlayerRig.DriverRootY, 0f); _body.transform.localRotation = Quaternion.identity; } // v1.68: жёстко в локальных координатах якоря кресла (без мирового рассинхрона).
                    else { _body.transform.position = van.transform.TransformPoint(PlayerRig.SeatedBodyRootLocal); _body.transform.rotation = Quaternion.LookRotation(van.transform.forward, van.transform.up); } // Фолбэк без якоря.
                    _body.SetDrivingWheelIK(true, van.LeftHandGrip, van.RightHandGrip); // Two-bone IK к LeftHandGrip/RightHandGrip (видят друзья в коопе).
                    _body.AnimateLocomotion(0f, 0f, 0f, true, false, false, false, dt, true, 0f);
                }
                else
                {
                    if (_body.WheelIKActive) _body.SetDrivingWheelIK(false, null, null); // Вышел из-за руля — сброс IK.
                    _body.transform.localPosition = Vector3.zero; // v1.54: сидящий пассажир — тело ровно в точке корня сиденья (без сдвига -0.40 в спинку кресла).
                    _body.AnimateLocomotion(_seated ? 0f : _velX, _seated ? 0f : _velZ, _seated ? 0f : _speed, _grounded, _sprint, _pendingJump, _pendingLand, dt, _seated, _seated ? 0f : _speed); // Animator: Seated или Idle/Walk/Run/Jump.
                }
                _body.SetRightArmEquipOverride(!_seated || _remoteDriving); // v1.54: у пассажира слой удержания предмета выключен — руки спокойно на бёдрах из позы Seated.
                if (_hand != null) _hand.SetVehicleWheelHidden(_remoteDriving || _seated); // v1.22/v1.54: у водителя и пассажира предмет в руке скрыт.
            }
            _pendingJump = false; _pendingLand = false; // Триггеры одноразовые.
        }
    }
}
