// The production startup, decision frames and barrier logic run unchanged. Only the
// game, Harmony installation results, clock, transport and unrelated hooks are stubs.
namespace MultiplayerStability
{
    public static class NetworkTests
    {
        static PhotonManager Net => PhotonManager.Instance;
        static readonly OwlcatModification Mod = new OwlcatModification();
        static void Check(bool ok, string test)
        {
            if (!ok) throw new Exception(test);
        }

        static void Init(string skip = "", bool pattern = true)
        {
            Harmony.Skip = skip;
            Harmony.Pattern = pattern;
            MultiplayerStabilityMain.Initialize(Mod);
            MultiplayerCompatibility.Reset("fixture");
            Net.LocalClientId = 1;
            Net.Sent.Clear();
            Net.Fail.Clear();
            Net.Stops = 0;
            Net.AllPlayers.Clear();
            Net.AllPlayers.AddRange(new[] { new Info(1), new Info(2) });
            Time.realtimeSinceStartup = 0;
        }

        static byte[] Hello(int actor)
        {
            Net.LocalClientId = actor;
            MultiplayerCompatibility.TrySendBuildHello();
            return Net.Sent[1];
        }

        static void Receive(int actor, byte[] data)
            => MultiplayerCompatibility.ReceiveCompatibilityFrame(actor, data);

        static byte[] Begin(int count = 2)
        {
            Init();
            var hello = Hello(2);
            Net.LocalClientId = 1;
            Receive(2, hello);
            if (count == 3)
            {
                Net.AllPlayers.Add(new Info(3));
                Receive(3, hello);
            }
            MultiplayerCompatibility.TryLatchLobby();
            Check(!MultiplayerCompatibility.SimulationFixesEnabled, "provisional lobby");
            Check(MultiplayerCompatibility.BeginTransferEpoch(), "begin");
            Check(MultiplayerCompatibility.ProtocolsEnabled, "healthy group");
            return Net.Sent[2];
        }

        static bool Poll(float time)
        {
            Time.realtimeSinceStartup = time;
            Check(SequencedLocks.TryLock(NetLockPointId.LoadingProcess, out bool done), "unexpected vanilla fallback");
            return done;
        }

        static void Reach(int from, byte[] frame)
            => Check(SequencedLocks.TryOnReceived(new NetPlayer(from), frame), "custom frame leaked");

        static StatefulRandom ScreenStream(StatefulRandom original)
        {
            LoadingScreenRngFix.Postfix(ref original);
            return original;
        }

        static void LoadingScreens()
        {
            var serialized = PFStatefulRandom.LoadingScreen;
            Init();
            Net.AllPlayers.RemoveAt(1);
            MultiplayerCompatibility.TryLatchLobby();
            Check(ScreenStream(serialized) == serialized, "solo loading screen changed");
            Init("LoadingScreenRngFix");
            Check(!MultiplayerStabilityMain.HooksReady, "missing loading screen hook advertised ready");
            var unavailable = Hello(2);
            Init();
            Receive(2, unavailable);
            Check(MultiplayerCompatibility.BeginTransferEpoch() && !MultiplayerCompatibility.ProtocolsEnabled
                && ScreenStream(serialized) == serialized, "incompatible peer changed loading screen");

            var decision = Begin();
            int before = serialized.Draws;
            int uiBefore = PFStatefulRandom.UI.Draws;
            // The two roles in the Prison capture consumed different numbers of draws.
            for (int i = 0; i < 6; ++i) ScreenStream(serialized).Draws++;
            Init();
            Net.LocalClientId = 2;
            Receive(1, decision);
            Check(ScreenStream(serialized) == serialized, "pending decision changed loading screen");
            Check(MultiplayerCompatibility.ApplyTransferEpoch(new PhotonActorNumber(1)), "receiver decision");
            for (int i = 0; i < 3; ++i) ScreenStream(serialized).Draws++;
            Check(serialized.Draws == before && PFStatefulRandom.UI.Draws == uiBefore + 9,
                "local draws advanced the serialized stream");
            var other = new StatefulRandom();
            Check(ScreenStream(other) == other && ScreenStream(null) == null, "overrode alternate result");
            MultiplayerCompatibility.Reset("room leave");
            Check(ScreenStream(serialized) == serialized, "loading fix leaked across rooms");
        }

        static void MissedDelivery()
        {
            Begin(3);
            Check(!Poll(0), "wait for group");
            var original = Net.Sent[2];
            Reach(2, original);
            Reach(3, original);
            Check(Poll(0.1f), "both peers reached");
            Net.Sent.Clear();
            Reach(2, original);
            Check(Net.Sent.Count == 1 && Net.Sent.ContainsKey(2), "answer only the retrying peer");
            var reply = Net.Sent[2];
            Check(reply[26] == 1 && original[26] == 0, "distinct recovery reply");
            Net.Sent.Clear();
            Reach(2, original);
            Check(Net.Sent.Count == 0, "duplicate retry throttled");
            Net.Fail.Add(3);
            Reach(3, original);
            Net.Fail.Clear();
            Time.realtimeSinceStartup = 2;
            Reach(2, reply);
            Reach(1, original);
            var bad = (byte[])original.Clone();
            bad[26] = 99;
            Reach(2, bad);
            Check(Net.Sent.Count == 0, "no reply loops, self replies or unknown kinds");
            Reach(3, original);
            Check(Net.Sent.Count == 1 && Net.Sent.ContainsKey(3), "retry after rejected reply");
            Check(!Poll(2), "retries do not release next ordinal");
            var next = Net.Sent[2];
            Reach(2, reply);
            Reach(3, next);
            Check(!Poll(2.1f), "stale reply ignored");
            Reach(2, next);
            Check(Poll(2.2f), "normal progress after replay");
            Net.Sent.Clear();
            Reach(2, original);
            Check(Net.Sent.Count == 0, "only reply for last completed ordinal");

            Begin();
            Check(!Poll(0), "new save waits");
            Reach(2, reply);
            Check(!Poll(0.1f), "reply from old save ignored");
            Reach(2, Net.Sent[2]);
            Check(Poll(0.2f), "new save advances normally");
            Net.Sent.Clear();
            Reach(2, original);
            Check(Net.Sent.Count == 0, "no replies to old saves");
        }

        public static void Run()
        {
            LoadingScreens();
            MissedDelivery();
            Init("OptionalDiagnostic");
            Check(MultiplayerStabilityMain.HooksReady, "diagnostic blocked play");
            MultiplayerStabilityMain.RecordTimeScale(false);
            Check(!MultiplayerStabilityMain.HooksReady, "later pattern mismatch");
            Init("", false);
            Check(!MultiplayerStabilityMain.HooksReady, "missed transpiler");
            Init("KelermorphWeaponFix+WeaponGroups");
            Check(!MultiplayerStabilityMain.HooksReady, "partial boss hooks");
            Init("ChargePathDiag+Partial_Patch");
            Check(!MultiplayerStabilityMain.HooksReady, "declined required hook");
            var notReady = Hello(2);
            Init();
            Receive(2, notReady);
            Check(MultiplayerCompatibility.BeginTransferEpoch() && !MultiplayerCompatibility.ProtocolsEnabled
                && Net.Sent[2][5] == 0, "incomplete remote must select vanilla");
            byte[] disabled = Net.Sent[2];
            Check(!SequencedLocks.TryLock(NetLockPointId.LoadingProcess, out _), "vanilla pass-through");
            byte[] decision = Begin();
            Check(decision[4] == 2 && disabled[4] == 1, "decision formats");
            Init();
            Receive(2, decision);
            var malformed = (byte[])decision.Clone();
            malformed[4] = 1;
            try
            {
                Receive(2, malformed);
                throw new Exception("accepted a malformed replacement");
            }
            catch (ArgumentException) {}
            Check(!MultiplayerCompatibility.ApplyTransferEpoch(new PhotonActorNumber(2)), "stale decision");
            Init("LockNetManager_Lock_Sequenced_Patch");
            Receive(2, decision);
            Check(!MultiplayerCompatibility.ApplyTransferEpoch(new PhotonActorNumber(2)), "unready receiver enabled");
            Receive(2, disabled);
            Check(MultiplayerCompatibility.ApplyTransferEpoch(new PhotonActorNumber(2))
                && !MultiplayerCompatibility.ProtocolsEnabled, "disabled v1 decision");
            Check(MultiplayerCompatibility.BeginTransferEpoch() && Net.Sent[2][5] == 0, "unready sender");

            Begin();
            Net.Fail.Add(2);
            Check(!MultiplayerCompatibility.BeginTransferEpoch() && !MultiplayerCompatibility.ProtocolsEnabled,
                "decision send failed");
            decision = Begin();
            Check(!Poll(0), "first peer waits");
            var first = Net.Sent[2];
            // Switch to a fresh receiver. No shared barrier state should survive this reset.
            Init();
            Net.LocalClientId = 2;
            Receive(1, decision);
            Check(MultiplayerCompatibility.ApplyTransferEpoch(new PhotonActorNumber(1)), "receive");
            Net.Fail.Add(1);
            Reach(1, first);
            Check(!Poll(0) && !Net.Sent.ContainsKey(1), "pre-buffered REACH and failed local send");
            Check(!Poll(0.5f) && !Poll(30) && !Poll(31), "never switch to vanilla during a wait");
            Check(SequencedLocks.TryGetProgress(NetLockPointId.LoadingProcess, out _, out int current,
                out int total, out bool me) && current == 1 && total == 2 && !me, "queued progress");
            Net.Fail.Clear();
            Check(Poll(32), "successful retry");
            Reach(1, first);
            Check(!Poll(33), "no replay across occurrences");
            Check(!MultiplayerCompatibility.ApplyTransferEpoch(new PhotonActorNumber(1)), "consume only once");

            Begin(3);
            Reach(2, first);
            Reach(3, first);
            Check(!Poll(0), "reject earlier save");
            var frame = Net.Sent[2];
            Net.Fail.Add(3);
            Reach(2, frame);
            Reach(3, frame);
            Check(Poll(1), "earlier enqueue survives failed retry");
            Check(!Poll(2), "next ordinal");
            var second = Net.Sent[2];
            Reach(2, second);
            Reach(3, second);
            Check(!Poll(3), "one unqueued peer");
            Net.Fail.Clear();
            Net.Fail.Add(2);
            Check(Poll(4), "per-peer partial retries");
            Check(!Poll(5), "next wait");
            var third = Net.Sent[3];
            var early = (byte[])third.Clone();
            early[6]++;
            Reach(3, early);
            Reach(3, third);
            MultiplayerCompatibility.RemovePeer(2);
            Check(Poll(6), "departed peer no longer required");
            Check(Poll(7), "early next ordinal preserved");
            Net.InvalidRecipient = true;
            Check(!Poll(8), "early REACH used once");
            var fourth = (byte[])early.Clone();
            fourth[6]++;
            Reach(3, fourth);
            Check(!Poll(9), "missing recipient");
            Net.InvalidRecipient = false;
            Check(Poll(10), "recipient available");
            Begin();
            for (int i = 0; i <= 35; i++)
                Check(!Poll(i), "slow peer must not release");
            Check(Net.Stops == 0, "slow peer must not disconnect");
            Reach(2, Net.Sent[2]);
            Check(Poll(36), "slow peer arrives");
            Net.Fail.Add(2);
            for (int i = 37; i <= 72; i++)
                Check(!Poll(i), "persistent local failure must not release");
            Check(Net.Stops == 1, "bounded failure uses native stop once");
            Console.WriteLine("PASS: loading screen RNG, readiness, decisions, epoch isolation, two/three-peer sends, retries, missed delivery, progress, departure and ordinals.");
        }
    }

    public static class Installation { public const string Version = "test"; public static bool Validate(object x) => true; }
    public static class EngineBuildGuard { public const string SupportedVersion = "test"; }
    public static class DesyncWatch { public static void Wire() {} public static void ResetTrace() {} }
    public static class LeakDetector { public static void Wire(Harmony h) {} }
    public static class OptionalDiagnostic {}
    public static class SleepingUnitsController_Tick_DeterministicSleep_Patch {}
    public static class EntityFader_Visible_NoSimWake_Patch {}
    public static class FogGateFix {}
    public static class TurnController_SetTime_DeterministicAiSpeed_Patch {}
    public static class AbilityCustomDirectMovement_HandleNecessaryTargets_Deterministic_Patch {}
    public static class ChargePathDiag { public class Partial_Patch {} }
    public static class PauseController_RequestPauseUi_LoadGuard_Patch {}
    public static class PauseController_IsPausedByPlayers_EpochRoster_Patch {}
    public static class DialogAnswerCommandFix
    {
        public static void ResetState() {}
        public class DialogAnswerGameCommand_StableAcceptance_Patch {}
    }
    public static class PsychicBodygloveFix {}
    public static class KelermorphWeaponFix
    {
        internal static bool Installed;
        public class WeaponEvent {}
        public class WeaponGroups {}
        public class BeforeDecision {}
    }
}
namespace HarmonyLib
{
    public enum MethodType { Getter }
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string name, Type[] args = null) {}
        public HarmonyPatch(Type type, string name, MethodType kind) {}
    }
    public class HarmonyPriority : Attribute { public HarmonyPriority(int n) {} }
    public static class Priority { public const int First = 800; }
    public class Harmony
    {
        public static string Skip;
        public static bool Pattern;
        Type type;
        public Harmony(string id) {}
        public Harmony CreateClassProcessor(Type t) { type = t; return this; }
        public List<MethodInfo> Patch()
        {
            var methods = typeof(string).GetMethods().Take(7).ToList();
            if (type == typeof(MultiplayerStability.FogGateFix))
                foreach (var m in methods) MultiplayerStability.MultiplayerStabilityMain.RecordFogSite(m, true);
            if (type == typeof(MultiplayerStability.TurnController_SetTime_DeterministicAiSpeed_Patch))
                MultiplayerStability.MultiplayerStabilityMain.RecordTimeScale(Pattern);
            return type.FullName == "MultiplayerStability." + Skip ? new List<MethodInfo>() : methods;
        }
    }
}
namespace Kingmaker.Utility.StatefulRandom
{
    public class StatefulRandom { public int Draws; }
}
namespace Kingmaker.Utility.Random
{
    public static class PFStatefulRandom
    {
        public static readonly StatefulRandom.StatefulRandom UI = new StatefulRandom.StatefulRandom();
        public static readonly StatefulRandom.StatefulRandom LoadingScreen = new StatefulRandom.StatefulRandom();
    }
}
namespace Kingmaker.Code.UI.MVVM.VM.LoadingScreen
{
    public class LoadingScreenVM { public StatefulRandom Random => PFStatefulRandom.LoadingScreen; }
}
namespace Kingmaker.Modding
{
    public class OwlcatModificationEnterPointAttribute : Attribute {}
    public class OwlcatModification
    {
        public OwlcatModification Logger => this;
        public void Log(string s) {}
        public OwlcatModification Manifest => this;
        public string Version = "test", UniqueName = "MultiplayerStability";
    }
}
namespace UnityEngine
{
    public static class Time { public static float realtimeSinceStartup; }
    public static class Mathf { public static int Max(int a,int b) => Math.Max(a,b); }
}
namespace Photon.Realtime { public class Player { public int ActorNumber; } }
namespace Kingmaker.Networking.NetGameFsm
{
    public class NetGame { public enum State { InLobby } public State CurrentState => State.InLobby; }
}
namespace Kingmaker.Networking
{
    public class SendMessageFailException : Exception { public SendMessageFailException(string s) : base(s) {} }
    public class MessageNetManager { public void OnMessage() {} }
    public class ModsNetManager
    {
        public void OnJoinedLobby() {} public void OnPlayerUpdate() {}
        public void OnPlayerLeftRoom() {} public void OnLeave() {}
    }
    public class LockNetManager
    {
        public void Lock() {} public void OnLockReceived() {} public void OnLeave() {} public void GetProgress() {}
    }
    public class SaveNetManager
    {
        public bool InProcess; public class SaveReceiveData {} public void DownloadSave() {}
    }
    public class ModData { public string Id = "MultiplayerStability", Version = "test"; }
    public struct PhotonActorNumber
    {
        public int ActorNumber;
        public PhotonActorNumber(int actor) { ActorNumber = actor; }
    }
    public class Info
    {
        public PhotonActorNumber Player;
        public Info(int actor) { Player = new PhotonActorNumber(actor); }
    }
    public class PhotonManager
    {
        public static PhotonManager Instance = new PhotonManager();
        public static NetGame NetGame = new NetGame();
        public bool InRoom = true, InvalidRecipient;
        public int LocalClientId, Stops;
        public void StopPlaying(string reason) { Stops++; }
        public List<Info> AllPlayers = new List<Info>();
        public HashSet<int> Fail = new HashSet<int>();
        public Dictionary<int,byte[]> Sent = new Dictionary<int,byte[]>();
        public bool SendMessageToOthers(byte code) => true;
        public bool SendMessageTo(PhotonActorNumber actor,byte code,byte[] bytes,int offset,int length)
        {
            if (Fail.Contains(actor.ActorNumber)) return false;
            Sent[actor.ActorNumber] = bytes;
            return true;
        }
        public PhotonActorNumber PlayerToActorNumber(NetPlayer p) => new PhotonActorNumber(InvalidRecipient ? 0 : p.Index);
        public bool ActorNumberToPhotonPlayer(PhotonActorNumber p, out Player player)
        { player = new Player { ActorNumber=p.ActorNumber }; return true; }
        public bool GetPlayerProperty(Player p, string name, out ModData[] mods)
        { mods = new[]{new ModData()}; return true; }
    }
    public enum NetLockPointId : byte { LoadingProcess = 1 }
    public struct NetPlayer
    {
        public int Index, Mask;
        public NetPlayer(int i, bool local=false) { Index=i; Mask=(1<<i) | (local?1:0); }
    }
    public struct NetPlayerGroup
    {
        int bits;
        public const int MaxPlayerIndex = 6;
        public static NetPlayerGroup Empty => default;
        public static NetPlayerGroup Offline => new NetPlayerGroup { bits=1 };
        public bool IsEmpty => bits == 0;
        public NetPlayerGroup Add(NetPlayer p) => new NetPlayerGroup { bits=bits | p.Mask };
        public NetPlayerGroup Del(NetPlayer p) => new NetPlayerGroup { bits=bits & ~p.Mask };
        public bool Contains(NetPlayer p) => (bits & p.Mask) == p.Mask;
        public bool Contains(NetPlayerGroup p) => (bits & p.bits) == p.bits;
        public NetPlayerGroup Intersection(NetPlayerGroup p) => new NetPlayerGroup { bits=bits & p.bits };
        public int Count() => System.Numerics.BitOperations.PopCount((uint)bits & ~1u);
    }
    public static class NetworkingManager
    {
        public static NetPlayer LocalNetPlayer => new NetPlayer(PhotonManager.Instance.LocalClientId,true);
    }
}
