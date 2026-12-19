using System.Collections.Generic;
using System.Diagnostics;

namespace Fishworks.NET
{
    /// <summary>
    /// Hands out FishNet connection ids, holding a returned id back for a while before it is used again.
    /// </summary>
    /// <remarks>An id reused at once could carry a late message, or a late lookup by game code, to a different player.</remarks>
    internal sealed class ConnectionIdPool
    {
        /// <summary>
        /// The id <see cref="Rent"/> returns when every id is taken.
        /// </summary>
        public const int UnsetId = -1;
        /// <summary>
        /// The ids given back, oldest first, each with the moment it may be given out again.
        /// </summary>
        private readonly Queue<ReturnedId> _returnedIds = new();
        /// <summary>
        /// The next id never given out before.
        /// </summary>
        private int _nextId;
        /// <summary>
        /// How long a returned id is held back, in <see cref="Stopwatch"/> ticks: five minutes.
        /// </summary>
        private static readonly long HoldTicks = 5L * 60L * Stopwatch.Frequency;

        /// <summary>
        /// Takes an id: the oldest returned one once its hold has passed, else a new one.
        /// </summary>
        /// <returns>The id, or <see cref="UnsetId"/> when every id is taken.</returns>
        public int Rent()
        {
            if (_returnedIds.Count > 0 && Stopwatch.GetTimestamp() >= _returnedIds.Peek().ReusableTimestamp)
                return _returnedIds.Dequeue().Id;

            // FishNet keeps int.MaxValue for its simulated client, so ids stop short of it.
            return _nextId < int.MaxValue - 1 ? _nextId++ : UnsetId;
        }

        /// <summary>
        /// Gives an id back, to be reused once its hold has passed.
        /// </summary>
        /// <param name="id">The id <see cref="Rent"/> gave out.</param>
        public void Return(int id) => _returnedIds.Enqueue(new(id, Stopwatch.GetTimestamp() + HoldTicks));

        /// <summary>
        /// Starts over from zero, for a new server session.
        /// </summary>
        public void Reset()
        {
            _returnedIds.Clear();
            _nextId = 0;
        }

        /// <summary>
        /// An id given back, and when it may be given out again.
        /// </summary>
        private readonly struct ReturnedId
        {
            /// <summary>
            /// The id.
            /// </summary>
            public readonly int Id;
            /// <summary>
            /// The <see cref="Stopwatch"/> timestamp from which the id may be given out again.
            /// </summary>
            public readonly long ReusableTimestamp;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="id">The id.</param>
            /// <param name="reusableTimestamp">The <see cref="Stopwatch"/> timestamp from which the id may be given out again.</param>
            public ReturnedId(int id, long reusableTimestamp)
            {
                Id = id;
                ReusableTimestamp = reusableTimestamp;
            }
        }
    }
}
