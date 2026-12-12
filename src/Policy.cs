using System;
using System.Collections.Generic;
using System.Linq;

namespace NetSwitch {
    public sealed class PriorityPolicy {
        sealed class Link {
            public bool Ready;
            public DateTime Since;
            public readonly Queue<DateTime> Drops = new Queue<DateTime>();
        }
        readonly Dictionary<string, Link> links = new Dictionary<string, Link>(StringComparer.OrdinalIgnoreCase);
        public string Active { get; private set; }
        public DateTime? ReturnAt { get; private set; }
        public string Pending { get; private set; }
        public void Reset() { Active = null; links.Clear(); ReturnAt = null; Pending = null; }
        public string Update(IList<string> order, ISet<string> ready, DateTime now, bool force) {
            foreach (string id in order) {
                Link l;
                bool up = ready.Contains(id);
                if (!links.TryGetValue(id, out l)) {
                    l = new Link { Ready = up, Since = now }; links[id] = l;
                } else if (l.Ready != up) {
                    if (l.Ready && !up) l.Drops.Enqueue(now);
                    l.Ready = up; l.Since = now;
                }
                while (l.Drops.Count > 0 && now - l.Drops.Peek() > TimeSpan.FromSeconds(60)) l.Drops.Dequeue();
            }
            ReturnAt = null; Pending = null;
            string first = order.FirstOrDefault(ready.Contains);
            if (force || Active == null || !ready.Contains(Active) || !order.Contains(Active)) {
                Active = first; return Active;
            }
            if (first != null && first != Active) {
                Link l = links[first];
                // A first connection or isolated interruption returns immediately.
                // Only repeated drops in the rolling minute trigger hysteresis.
                int delay = l.Drops.Count >= 4 ? 30 : l.Drops.Count >= 3 ? 10 : l.Drops.Count >= 2 ? 3 : 0;
                DateTime at = l.Since.AddSeconds(delay);
                if (now >= at) Active = first;
                else { ReturnAt = at; Pending = first; }
            }
            return Active;
        }
    }
}
