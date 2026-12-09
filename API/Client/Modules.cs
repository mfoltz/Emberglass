using Emberglass.API.Shared;
using Emberglass.Network;
using HarmonyLib;
using ProjectM.Network;
using ProjectM;
using Stunlock.Core;
using Unity.Entities;
using static Emberglass.API.Shared.VEvents;

namespace Emberglass.API.Client;
public static class ClientModules
{
    public static IReadOnlyCollection<Type> Modules => _modules;
    static readonly Type[] _modules =
    [
        typeof(ConnectionModules.ClientHandshakeModule)
    ];
    internal static void Bootstrap()
    {
        try
        {
            foreach (Type module in Modules)
            {
                Activator.CreateInstance(module);
            }
        }
        catch (Exception ex)
        {
            VWorld.Log.LogError($"Failed to bootstrap client event modules: {ex}");
        }
    }
    public static class ConnectionModules
    {
        public readonly struct ClientHandshake : IGameEvent;
        internal struct FreshWorldGate
        {
            private ulong? retired, admitted;
            internal bool CanAssign(ulong world) => world != retired && world != admitted;
            internal void Admit(ulong world) => admitted = world;
            internal bool Retire(ulong world)
            {
                if (world == retired) return false;
                retired = world;
                admitted = null;
                return true;
            }
        }
        public class ClientHandshakeModule : GameEvent<ClientHandshake>
        {
            static ClientHandshakeModule _instance;
            static Harmony _harmony;
            static FreshWorldGate _gate;
            static ulong? _pendingWorld;
            static Entity _pendingUser;
            static ulong? _platformId;
            static int _worldReceiptCount;

            static int _pendingReceipt;
            static int _originalAssignment;

            enum HandshakeCheck
            {
                ModuleUnavailable, NullAssignment, WrongWorld, WorldIneligible,
                LocalUserUnavailable, UserMismatch, UserMissing, UserComponentMissing, PlatformIdMissing,
                TransportPending, NetworkIdMissing, CharacterUnavailable, NullCharacter, CharacterMissing,
                PlayerCharacterMissing, OwnerMismatch, SenderCalled, CharacterLinkPending, CharacterLinkMismatch
            }

            static int RecordWorld(string callback, World world)
            {
                const int limit = 16;
                if (_worldReceiptCount > limit) return 0;
                if (++_worldReceiptCount > limit)
                {
                    VWorld.Log.LogInfo("[VNetwork.World] receipt limit exceeded.");
                    return 0;
                }
                string sequence = world != null && world.IsCreated
                    ? world.SequenceNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "unavailable";
                VWorld.Log.LogInfo($"[VNetwork.World] seq={_worldReceiptCount} callback={callback} world={sequence}");
                return _worldReceiptCount;
            }
            static PrefabGUID TombCoffinSpawn { get; } = new(722466953);
            public override void Initialize()
            {
                _harmony = Harmony.CreateAndPatchAll(typeof(Patch), MyPluginInfo.PLUGIN_GUID);
            }
            public override void Uninitialize()
            {
                _harmony?.UnpatchSelf();
                ClearSession();
                _gate = default;
                _worldReceiptCount = 0;
                _instance = null;
            }
            public ClientHandshakeModule()
            {
                _instance = this;
                ModuleRegistry.Register(_instance);
            }
            static void ClearSession()
            {
                PendingFrameSnapshot.Close();
                _pendingWorld = null;
                _pendingUser = Entity.Null;
                _originalAssignment = 0;
                _pendingReceipt = 0;
                PacketRelay.ResetClientHandshakeState(_platformId, "client disconnect");
                _platformId = null;
            }

            static bool Current(World world)
            {
                if (world == null || !world.IsCreated) return false;
                var current = WorldUtility.FindClientWorld();
                return current != null && current.IsCreated && current.SequenceNumber == world.SequenceNumber;
            }

            internal static int EnterPendingFrame()
            {
                int assignment = _originalAssignment;
                if (assignment != 0 && _pendingWorld.HasValue)
                {
                    PendingFrameSnapshot.Enter();
                    return assignment;
                }
                return 0;
            }

            internal static void RetryPendingAssignment(int frameAssignment)
            {
                bool observed = frameAssignment != 0 && frameAssignment == _originalAssignment;
                if (!_pendingWorld.HasValue || !VWorld.IsClient)
                {
                    if (observed) PendingFrameSnapshot.Publish(PendingFrameSnapshot.NotClient);
                    else if (frameAssignment != 0 && !_pendingWorld.HasValue)
                        PendingFrameSnapshot.Publish(PendingFrameSnapshot.EndedDuringDrain);
                    return;
                }
                var world = WorldUtility.FindClientWorld();
                if (world == null || !world.IsCreated || world.SequenceNumber != _pendingWorld.Value)
                {
                    if (observed) PendingFrameSnapshot.Publish(PendingFrameSnapshot.ResultBase + (byte)HandshakeCheck.WrongWorld);
                    return;
                }
                var check = TryStart(world, _pendingUser);
                if (observed) PendingFrameSnapshot.Publish((byte)(PendingFrameSnapshot.ResultBase + (byte)check));
            }

            static HandshakeCheck TryStart(World world, Entity assigned, int assignmentReceipt = 0)
            {
                if (_instance == null) return HandshakeCheck.ModuleUnavailable;
                if (assigned == Entity.Null) return HandshakeCheck.NullAssignment;
                if (!Current(world)) return HandshakeCheck.WrongWorld;
                ulong sequence = world.SequenceNumber;
                if (!_gate.CanAssign(sequence)) return HandshakeCheck.WorldIneligible;
                if (_pendingWorld != sequence || _pendingUser != assigned)
                {
                    _pendingReceipt = 0;
                    _originalAssignment = 0;
                }
                _pendingWorld = sequence;
                _pendingUser = assigned;
                if (assignmentReceipt != 0)
                {
                    _pendingReceipt = assignmentReceipt;
                    _originalAssignment = assignmentReceipt;
                    PendingFrameSnapshot.Begin(sequence, assignmentReceipt, assigned.Index, assigned.Version);
                    VWorld.Log.LogInfo($"[VNetwork.Assignment] seq={assignmentReceipt} world={sequence} user={assigned.Index},{assigned.Version}");
                    VWorld.Log.LogInfo($"[VNetwork.Pending] assignment={assignmentReceipt} stored=true");
                }

                if (!ConsoleShared.TryGetLocalUserInCurrentWorld(out var local, world)) return HandshakeCheck.LocalUserUnavailable;
                if (local != assigned) return HandshakeCheck.UserMismatch;

                var manager = world.EntityManager;
                if (!manager.Exists(local)) return HandshakeCheck.UserMissing;
                if (!manager.HasComponent<User>(local)) return HandshakeCheck.UserComponentMissing;
                var user = manager.GetComponentData<User>(local);
                if (user.PlatformId == 0) return HandshakeCheck.PlatformIdMissing;

                if (!PacketRelay.ClientTransportInitialized) return HandshakeCheck.TransportPending;
                if (!manager.HasComponent<NetworkId>(local)) return HandshakeCheck.NetworkIdMissing;
                if (!ConsoleShared.TryGetLocalCharacterInCurrentWorld(out var character, world)) return HandshakeCheck.CharacterUnavailable;
                if (character == Entity.Null) return HandshakeCheck.NullCharacter;
                if (!manager.Exists(character)) return HandshakeCheck.CharacterMissing;
                if (!manager.HasComponent<PlayerCharacter>(character)) return HandshakeCheck.PlayerCharacterMissing;
                if (!user.LocalCharacter.TryGetSyncedEntity(out var linkedCharacter)) return HandshakeCheck.CharacterLinkPending;
                if (linkedCharacter != character) return HandshakeCheck.CharacterLinkMismatch;
                var owner = manager.GetComponentData<PlayerCharacter>(character).UserEntity;
                if (owner != Entity.Null && owner != local)
                {
                    if (_originalAssignment != 0)
                        PendingFrameSnapshot.RecordOwnerMismatch(character.Index, character.Version, owner.Index, owner.Version);
                    return HandshakeCheck.OwnerMismatch;
                }

                var receiver = manager.GetComponentData<NetworkId>(local);
                int originalAssignment = _originalAssignment;
                _originalAssignment = 0;
                _gate.Admit(sequence);
                _pendingWorld = null;
                _pendingReceipt = 0;
                _platformId = user.PlatformId;
                PacketRelay.StartClientHandshake(manager, local, character, receiver, user);
                VWorld.Log.LogInfo($"[VNetwork.Send] assignment={originalAssignment} world={sequence} owner={local.Index},{local.Version} player={user.PlatformId}");
                _instance.Raise(new());
                return HandshakeCheck.SenderCalled;
            }

            static class Patch
            {
                [HarmonyPatch(typeof(ClientBootstrapSystem), nameof(ClientBootstrapSystem.OnClientDisconnected))]
                [HarmonyPrefix]
                static void OnDisconnect(ClientBootstrapSystem __instance) => RetireWorld(__instance.World, "retired-disconnect");

                static void RetireWorld(World world, string callback)
                {
                    if (Current(world) && _gate.Retire(world.SequenceNumber))
                    {
                        RecordWorld(callback, world);
                        ClearSession();
                    }
                }

                [HarmonyPatch(typeof(ClientBootstrapSystem), nameof(ClientBootstrapSystem.OnDestroy))]
                [HarmonyPrefix]
                static void OnWorldDestroy(ClientBootstrapSystem __instance) => RetireWorld(__instance.World, "retired-destroy");

                [HarmonyPatch(typeof(LocalUserSystem), nameof(LocalUserSystem.MakeLocalUserAndAssignCamera))]
                [HarmonyPostfix]
                static void OnAssignment(LocalUserSystem __instance, Entity __0)
                {
                    var world = __instance.World;
                    _originalAssignment = 0;
                    int receipt = RecordWorld("assignment", world);
                    var check = TryStart(world, __0, receipt);
                    if (receipt != 0 && check is HandshakeCheck.ModuleUnavailable or HandshakeCheck.NullAssignment
                        or HandshakeCheck.WrongWorld or HandshakeCheck.WorldIneligible)
                        VWorld.Log.LogInfo($"[VNetwork.Pending] assignment={receipt} stored=false check={check}");
                }

                [HarmonyPatch(typeof(LocalUserSystem), nameof(LocalUserSystem.OnUpdate))]
                [HarmonyPostfix]
                static void OnUserUpdate(LocalUserSystem __instance)
                {
                    if (_pendingWorld.HasValue && __instance.World.SequenceNumber == _pendingWorld)
                    {
                        int receipt = _pendingReceipt;
                        _pendingReceipt = 0;
                        var check = TryStart(__instance.World, _pendingUser);
                        if (receipt != 0)
                            VWorld.Log.LogInfo($"[VNetwork.Pending] assignment={receipt} first-update={check}");
                    }
                }

                [HarmonyPatch(typeof(Destroy_TravelBuffSystem), nameof(Destroy_TravelBuffSystem.OnUpdate))]
                [HarmonyPostfix]
                static void HandleInputPostfix(Destroy_TravelBuffSystem __instance)
                {
                    using NativeAccessor<Entity> entities = __instance.__query_615927226_0.ToEntityArrayAccessor();

                    try
                    {
                        for (int i = 0; i < entities.Length; i++)
                        {
                            Entity entity = entities[i];
                            PrefabGUID prefabGuid = entity.GetPrefabGuid();

                            if (prefabGuid.Equals(TombCoffinSpawn) && _pendingWorld == __instance.World.SequenceNumber)
                            {
                                TryStart(__instance.World, _pendingUser);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        VWorld.Log.LogError($"Error in ClientHandshakeModule: {ex}");
                    }
                }
            }
        }
    }
}
