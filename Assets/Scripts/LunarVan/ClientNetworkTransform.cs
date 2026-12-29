using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace LunarVan
{
    /// <summary>
    /// v1.41: клиент-авторитетный NetworkTransform для сетевых игроков (владелец-клиент двигает свой префаб,
    /// сервер ретранслирует состояние остальным). Используется вместе с NetworkObject на CoopPlayer/Player prefab.
    /// </summary>
    [DisallowMultipleComponent]
    public class ClientNetworkTransform : NetworkTransform
    {
        protected override bool OnIsServerAuthoritative() => false; // Владелец (клиент) авторитетен для своей позиции/поворота.

        public override void OnNetworkSpawn()
        {
            AuthorityMode = AuthorityModes.Owner;
            UseUnreliableDeltas = true; // v1.73: координаты/повороты — быстрый канал без подтверждений доставки.
            base.OnNetworkSpawn();
        }
    }
}
