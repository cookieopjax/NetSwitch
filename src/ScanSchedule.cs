using System;

namespace NetSwitch {
    // Accessed only on the WinForms thread. Times are monotonic milliseconds.
    internal sealed class ScanSchedule {
        long next, nextEvent;
        int followUp;
        bool pending;

        public bool Due(long now, bool signal) {
            if (signal) pending = true;
            if (pending && now >= nextEvent) {
                pending = false;
                nextEvent = now + 150;
                Changed(now);
                return true;
            }
            if (now < next) return false;
            if (followUp == 1) { next = now + 600; followUp = 2; }
            else if (followUp == 2) { next = now + 1500; followUp = 0; }
            else next = now + 5000;
            return true;
        }

        // Follow link-up through address assignment and gateway availability.
        public void Changed(long now) {
            next = now + 200;
            followUp = 1;
        }
    }
}
