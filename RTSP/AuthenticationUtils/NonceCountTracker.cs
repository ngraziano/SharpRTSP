namespace Rtsp.AuthenticationUtils;

using System;
using System.Collections.Generic;
using System.Threading;


internal sealed class NonceCountTracker(int capacity = 10_000)
{
    /// <summary>
    /// The number of bits in the sliding window for replay detection.
    /// </summary>
    /// <remarks>
    /// 64 is the maximum that can be represented in a ulong.
    /// </remarks>
    private const int WindowSize = 64;

    private sealed class State
    {
        public uint Highest;
        public ulong Seen;
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<string, State> _states = [with(StringComparer.Ordinal)];
    private readonly PriorityQueue<string, long> _byAge = new();

    // Unknown nonces issued at or before this timestamp are rejected.
    private long _floorMs = long.MinValue;

    public NonceCountResult RegisterAndValidate(string nonce, long issuedAtMs, uint nc, long expiredUpToMs)
    {
        lock (_lock)
        {
            while (_byAge.TryPeek(out _, out long oldest) && oldest <= expiredUpToMs)
            {
                RemoveOldest();
            }

            if (!_states.TryGetValue(nonce, out State? state))
            {
                if (issuedAtMs > _floorMs && _states.Count >= capacity)
                {
                    RemoveOldest();
                }

                if (issuedAtMs <= _floorMs)
                {
                    return NonceCountResult.Expired;
                }

                state = new State();
                _states.Add(nonce, state);
                _byAge.Enqueue(nonce, issuedAtMs);
            }

            if (nc > state.Highest)
            {
                // Advance the window and mark the new nonce count as seen.
                uint shift = nc - state.Highest;
                state.Seen = shift < WindowSize ? (state.Seen << (int)shift) | 1UL : 1UL;
                state.Highest = nc;
                return NonceCountResult.Ok;
            }

            uint back = state.Highest - nc;
            // If the nonce count is outside the window or has already been seen, it's a replay.
            if (back >= WindowSize || (state.Seen & (1UL << (int)back)) != 0)
            {
                return NonceCountResult.Replay;
            }

            state.Seen |= 1UL << (int)back;
            return NonceCountResult.Ok;
        }
    }

    private void RemoveOldest()
    {
        if (_byAge.TryDequeue(out string? nonce, out long issuedAtMs))
        {
            _states.Remove(nonce);
            _floorMs = Math.Max(_floorMs, issuedAtMs);
        }
    }
}
internal enum NonceCountResult { Ok, Replay, Expired }
