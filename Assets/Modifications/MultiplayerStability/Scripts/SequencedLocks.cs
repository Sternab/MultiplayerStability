// The game reuses a loading point. A save-specific ID separates transfers and an
// ordinal separates occurrences. Reliable enqueue is not an acknowledgement.
// Never fall back to a fresh vanilla accumulator halfway through a barrier.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Kingmaker.Networking;
using UnityEngine;

namespace MultiplayerStability
{
    internal static class SequencedLocks
    {
        private const uint Magic = 0x4B4C534D; // MSLK
        private const byte ProtocolVersion = 3;
        private const byte Reach = 0;
        private const byte Reply = 1;
        private const int FrameSize = 27; // magic, version, point, ordinal, save ID, kind
        private const float RetrySeconds = 1f;
        private const float WarningSeconds = 30f;

        private sealed class Barrier
        {
            public int Sequence;
            public bool Active;
            public float Started;
            public float NextSend;
            public bool Warned;
            public bool SendFailed;
            public int Attempts;
            public NetPlayerGroup Received;
            public NetPlayerGroup Early;
            public NetPlayerGroup Queued;
            public float[] NextReply;
        }

        private static readonly Dictionary<byte, Barrier> Points = new Dictionary<byte, Barrier>();
        private static Guid s_epoch;
        private static bool s_stopping;
        private static bool s_loggedActive;
        private static bool s_loggedFailure;
        private static bool s_loggedProgressFailure;

        private static Barrier Get(byte point)
        {
            if (!Points.TryGetValue(point, out var barrier))
                Points.Add(point, barrier = new Barrier());
            return barrier;
        }

        internal static void ResetBaseline(string reason, Guid epoch = default)
        {
            Points.Clear();
            s_epoch = epoch;
            s_stopping = false;
            s_loggedFailure = false;
            MultiplayerStabilityMain.LogNoThrow("[SeqLock] Baseline reset (" + reason + ").");
        }

        internal static bool TryLock(NetLockPointId pointId, out bool result)
        {
            result = false;
            if (!MultiplayerCompatibility.ProtocolsEnabled)
                return false;
            if (s_stopping)
                return true;

            try
            {
                byte point = (byte)pointId;
                var barrier = Get(point);
                float now = Time.realtimeSinceStartup;
                if (!barrier.Active)
                {
                    barrier.Active = true;
                    barrier.Started = now;
                    LogActiveOnce();
                    MultiplayerStabilityMain.LogNoThrow(
                        "[SeqLock] Reached barrier #" + barrier.Sequence + " (point " + pointId + ").");
                }

                var local = NetworkingManager.LocalNetPlayer;
                if (s_epoch == Guid.Empty || local.Index < 1
                    || !MultiplayerCompatibility.TryGetEpochParticipants(out var participants)
                    || !participants.Contains(local))
                    return true;

                // The local player's bit includes the offline bit. Departures remove their
                // bit from the epoch participants; a briefly empty active list does not.
                var others = participants.Del(local);
                if (now >= barrier.NextSend)
                {
                    barrier.NextSend = now + RetrySeconds;
                    barrier.Attempts++;
                    Announce(point, barrier, others);
                }

                if (barrier.Queued.Contains(others) && barrier.Received.Contains(others))
                {
                    // A faster peer can already be waiting at the next occurrence.
                    Points[point] = new Barrier { Sequence = barrier.Sequence + 1, Received = barrier.Early };
                    result = true;
                    MultiplayerStabilityMain.LogNoThrow(
                        "[SeqLock] Barrier #" + barrier.Sequence + " (point " + point + ") complete.");
                }
                // Do not terminate a session just because another player is still loading.
                // Count attempts too: a single long frame must not exhaust the retry budget.
                else if (now - barrier.Started >= WarningSeconds && barrier.Attempts >= 30
                    && !barrier.Queued.Contains(others))
                {
                    MultiplayerStabilityMain.LogNoThrow("[SeqLock][ERR] Cannot announce " + pointId
                        + " #" + barrier.Sequence + " after " + barrier.Attempts
                        + " attempts. Stopping local co-op instead of releasing an incomplete barrier.");
                    s_stopping = true;
                    try { PhotonManager.Instance.StopPlaying("MultiplayerStability: loading barrier send failure"); }
                    catch
                    {
                        s_stopping = false;
                        barrier.Attempts = 0;
                        throw;
                    }
                }
                else if (now - barrier.Started >= WarningSeconds && !barrier.Warned)
                {
                    barrier.Warned = true;
                    MultiplayerStabilityMain.LogNoThrow("[SeqLock][WARN] Still waiting at " + pointId
                        + " #" + barrier.Sequence + " after 30s; queued=" + barrier.Queued
                        + " reached=" + barrier.Received + " required=" + others + ". Continuing retries.");
                }
            }
            catch (Exception e)
            {
                WarnOnce("Barrier poll failed; retrying: " + e.Message);
            }
            return true;
        }

        private static byte[] Frame(byte point, int sequence, byte kind)
        {
            var frame = new byte[FrameSize];
            WriteUInt32(frame, 0, Magic);
            frame[4] = ProtocolVersion;
            frame[5] = point;
            WriteInt32(frame, 6, sequence);
            Buffer.BlockCopy(s_epoch.ToByteArray(), 0, frame, 10, 16);
            frame[26] = kind;
            return frame;
        }

        private static bool TrySend(NetPlayer peer, byte[] frame)
        {
            try
            {
                var photon = PhotonManager.Instance;
                if (photon == null) return false;
                var target = photon.PlayerToActorNumber(peer);
                return target.ActorNumber > 0 && photon.SendMessageTo(target, 8, frame, 0, frame.Length);
            }
            catch (Exception e)
            {
                WarnOnce("Barrier send failed: " + e.Message);
                return false;
            }
        }

        private static void Announce(byte point, Barrier barrier, NetPlayerGroup others)
        {
            // A broadcast can succeed with no recipients. Remember per-peer successes.
            if (others.IsEmpty) return;
            var frame = Frame(point, barrier.Sequence, Reach);
            for (int i = 1; i <= NetPlayerGroup.MaxPlayerIndex; i++)
            {
                var peer = new NetPlayer(i);
                if (!others.Contains(peer))
                    continue;
                if (TrySend(peer, frame))
                {
                    barrier.Queued = barrier.Queued.Add(peer);
                    continue;
                }
                if (!barrier.SendFailed)
                {
                    barrier.SendFailed = true;
                    MultiplayerStabilityMain.LogNoThrow("[SeqLock][WARN] Could not queue point " + point
                        + " #" + barrier.Sequence + " for player " + i + "; retrying.");
                }
            }
        }

        internal static bool TryOnReceived(NetPlayer player, ReadOnlySpan<byte> bytes)
        {
            bool ours = HasMagic(bytes);
            if (!MultiplayerCompatibility.ProtocolsEnabled)
                return ours;
            if (!ours || bytes.Length != FrameSize || bytes[4] != ProtocolVersion
                || (bytes[26] != Reach && bytes[26] != Reply))
            {
                WarnOnce("Ignored unexpected lock frame during a sequenced load.");
                return true;
            }
            if (s_stopping || s_epoch == Guid.Empty || new Guid(bytes.Slice(10, 16)) != s_epoch)
                return true;
            if (!MultiplayerCompatibility.TryGetEpochParticipants(out var participants)
                || player.Index < 1 || player.Index > NetPlayerGroup.MaxPlayerIndex || !participants.Contains(player))
                return true;

            var barrier = Get(bytes[5]);
            int sequence = ReadInt32(bytes, 6);
            // A reply can only satisfy our own outstanding reach. Never answer it or
            // buffer it for a later occurrence, even when both peers have advanced.
            if (bytes[26] == Reply)
            {
                if (sequence == barrier.Sequence && barrier.Active && barrier.Queued.Contains(player))
                    barrier.Received = barrier.Received.Add(player);
                return true;
            }
            if (sequence == barrier.Sequence)
                barrier.Received = barrier.Received.Add(player);
            else if (sequence == barrier.Sequence + 1 && barrier.Active && barrier.Queued.Contains(player))
                barrier.Early = barrier.Early.Add(player);
            else if (barrier.Sequence > 0 && sequence == barrier.Sequence - 1)
                ReplyToRetry(player, bytes[5], barrier);
            return true;
        }

        // We no longer poll the completed occurrence. A peer that missed our reach
        // can still retry it. Answer that peer only; never alter current progress.
        private static void ReplyToRetry(NetPlayer peer, byte point, Barrier barrier)
        {
            try
            {
                var local = NetworkingManager.LocalNetPlayer;
                if (local.Index < 1 || peer.Index == local.Index) return;
                float now = Time.realtimeSinceStartup;
                if (barrier.NextReply == null)
                    barrier.NextReply = new float[NetPlayerGroup.MaxPlayerIndex + 1];
                if (now < barrier.NextReply[peer.Index]) return;
                barrier.NextReply[peer.Index] = now + RetrySeconds;
                TrySend(peer, Frame(point, barrier.Sequence - 1, Reply));
            }
            catch (Exception e)
            {
                WarnOnce("Could not answer loading retry: " + e.Message);
            }
        }

        private static void WarnOnce(string reason)
        {
            if (s_loggedFailure) return;
            s_loggedFailure = true;
            MultiplayerStabilityMain.LogNoThrow("[SeqLock][WARN] " + reason);
        }

        internal static bool TryGetProgress(
            NetLockPointId pointId, out bool result, out int current, out int target, out bool me)
        {
            result = me = false;
            current = target = 0;
            if (!MultiplayerCompatibility.ProtocolsEnabled)
                return false;
            try
            {
                if (!Points.TryGetValue((byte)pointId, out var barrier) || !barrier.Active
                    || !MultiplayerCompatibility.TryGetEpochParticipants(out var participants))
                    return false;
                var local = NetworkingManager.LocalNetPlayer;
                me = barrier.Queued.Contains(participants.Del(local));
                var reached = me ? barrier.Received.Add(local) : barrier.Received;
                current = reached.Intersection(participants).Count();
                target = Mathf.Max(1, participants.Count());
                result = true;
                return true;
            }
            catch (Exception e)
            {
                if (!s_loggedProgressFailure)
                {
                    s_loggedProgressFailure = true;
                    MultiplayerStabilityMain.LogNoThrow("[SeqLock][WARN] Progress unavailable: " + e.Message);
                }
                return false;
            }
        }

        private static void LogActiveOnce()
        {
            if (s_loggedActive)
                return;
            MultiplayerStabilityMain.LogNoThrow(
                "[SeqLock] Active under exact-build compatibility latch.");
            s_loggedActive = true;
        }

        private static bool HasMagic(ReadOnlySpan<byte> bytes)
            => bytes.Length >= 4 && ReadUInt32(bytes, 0) == Magic;

        private static void WriteInt32(byte[] buffer, int offset, int value)
            => WriteUInt32(buffer, offset, unchecked((uint)value));

        private static void WriteUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static uint ReadUInt32(ReadOnlySpan<byte> buffer, int offset)
            => (uint)(buffer[offset]
                | (buffer[offset + 1] << 8)
                | (buffer[offset + 2] << 16)
                | (buffer[offset + 3] << 24));

        private static int ReadInt32(ReadOnlySpan<byte> buffer, int offset)
            => unchecked((int)ReadUInt32(buffer, offset));
    }

    [HarmonyPatch(typeof(LockNetManager), nameof(LockNetManager.Lock))]
    internal static class LockNetManager_Lock_Sequenced_Patch
    {
        private static bool Prefix(NetLockPointId pointId, ref bool __result)
        {
            if (!SequencedLocks.TryLock(pointId, out bool result))
                return true;
            __result = result;
            return false;
        }
    }

    [HarmonyPatch(typeof(LockNetManager), nameof(LockNetManager.OnLockReceived))]
    internal static class LockNetManager_OnLockReceived_Sequenced_Patch
    {
        private static bool Prefix(NetPlayer player, ReadOnlySpan<byte> bytes)
            => !SequencedLocks.TryOnReceived(player, bytes);
    }

    [HarmonyPatch(typeof(LockNetManager), nameof(LockNetManager.GetProgress))]
    internal static class LockNetManager_GetProgress_Sequenced_Patch
    {
        private static bool Prefix(
            NetLockPointId pointId,
            ref bool __result,
            ref int current,
            ref int target,
            ref bool me)
        {
            if (!SequencedLocks.TryGetProgress(
                pointId, out bool result, out int progress, out int total, out bool local))
            {
                return true;
            }

            __result = result;
            current = progress;
            target = total;
            me = local;
            return false;
        }
    }

    [HarmonyPatch(typeof(LockNetManager), nameof(LockNetManager.OnLeave))]
    internal static class LockNetManager_OnLeave_ResetSeq_Patch
    {
        private static void Postfix() => SequencedLocks.ResetBaseline("room leave");
    }
}
