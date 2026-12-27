using LightInDark.Core;
using LightInDark.RPCs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LightInDark.Game
{
    public class GameManager : SimpleLifespan, IGame
    {
        private static GameManager _instance;
        public static GameManager Instance => _instance ??= new GameManager();
        private readonly List<IGameOperator> _entities = new();
        private Player _localPlayer;

        public Player LocalPlayer
        {
            get
            {
                var local = PlayerControl.LocalPlayer;
                if (local == null || local.PlayerId == byte.MaxValue || local.Data == null || local.Data.Disconnected) return null;
                if (_localPlayer == null || _localPlayer.Control != local)
                    _localPlayer = GetPlayer(local.PlayerId);
                return _localPlayer;
            }
        }

        private GameManager() { }

        public void Initialize()
        {
            try
            {
                RemoveExpiredEntities();
                var local = PlayerControl.LocalPlayer;
                if (local != null) _localPlayer = GetOrCreate(local);
                foreach (var pc in PlayerControl.AllPlayerControls)
                {
                    if (pc == null || pc == local || (local != null && pc.PlayerId == local.PlayerId)) continue;
                    GetOrCreate(pc);
                }
                RpcDefinitions.FlushPendingRoles();
                LightLogger.Log($"[GameManager] 初始化完成：本地玩家={LocalPlayer?.Control.PlayerId}，玩家数={AllPlayers.Count()}");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameManager.Initialize", ex);
            }
        }

        public Player GetPlayer(byte playerId)
        {
            try
            {
                if (playerId == byte.MaxValue) return null;
                var local = PlayerControl.LocalPlayer;
                if (local != null && local.PlayerId == playerId) return GetOrCreate(local);
                foreach (var pc in PlayerControl.AllPlayerControls)
                    if (pc != null && pc.PlayerId == playerId && pc.Data != null && !pc.Data.Disconnected)
                        return GetOrCreate(pc);
                return null;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameManager.GetPlayer", ex);
                return null;
            }
        }

        private Player GetOrCreate(PlayerControl control)
        {
            if (control.PlayerId == byte.MaxValue || control.Data == null || control.Data.Disconnected) return null;
            foreach (var entity in _entities)
            {
                if (entity is not Player existing || existing.Control == null || existing.Control.PlayerId != control.PlayerId) continue;
                if (existing.Control == control) return existing;

                // 换房后可能复用同一个玩家编号，但不能复用旧职业。
                UnregisterEntity(existing);
                existing.Release();
                break;
            }
            var player = new Player(control);
            RegisterEntity(player, this);
            return player;
        }

        public IEnumerable<Player> AllPlayers => _entities.OfType<Player>();

        public void RegisterEntity(IGameOperator entity, ILifespan lifespan)
        {
            _entities.Add(entity);
        }

        public void UnregisterEntity(IGameOperator entity)
        {
            if (ReferenceEquals(_localPlayer, entity)) _localPlayer = null;
            _entities.Remove(entity);
        }

        private void RemoveExpiredEntities()
        {
            for (int i = _entities.Count - 1; i >= 0; i--)
            {
                var entity = _entities[i];
                if (entity is Player player)
                {
                    // 死亡不代表离线，保留鬼魂职业和复活时需要的实体。
                    var pc = player.Control;
                    if (pc != null && (pc.Data == null || !pc.Data.Disconnected)) continue;
                    UnregisterEntity(player);
                    player.Release();
                }
                else if (entity == null || entity.IsDeadObject)
                {
                    _entities.RemoveAt(i);
                    entity?.OnReleased();
                }
            }
        }

        public void Update()
        {
            try
            {
                RemoveExpiredEntities();
                RpcDefinitions.FlushPendingRoles();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameManager.Update", ex);
            }
        }

        public new void Release()
        {
            try
            {
                RpcDefinitions.ClearPendingRoles();
                foreach (var player in AllPlayers.ToArray()) player.Release();
                _entities.Clear();
                _localPlayer = null;
                base.Release();
                _instance = null;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameManager.Release", ex);
            }
        }
    }
}
