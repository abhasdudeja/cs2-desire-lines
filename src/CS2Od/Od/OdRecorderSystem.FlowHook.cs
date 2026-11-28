using System;
using Unity.Entities;

namespace CS2Od
{
    /// <summary>
    /// A listener on the recorder's decode loop that also wants each mover's PathElement buffer (the road-flow overlay, docs/OD_FLOW.md). The recorder knows only this
    /// interface: it offers every decoded trip that has a computed route, in the same loop and under the same wall-clock budget as its own work, and says when a
    /// cycle begins and ends. With no observer installed (the default) the whole cost is one static null check per mover. Read-only: an observer must not write the game.
    /// </summary>
    public interface IOdPathObserver
    {
        /// <summary>Once per tick of a cycle, before its movers: refresh ComponentLookup / BufferLookup handles from the system (they need Update each tick).</summary>
        void Tick(SystemBase system);

        /// <summary>A cycle starts (slice = the two-hour slice of the game clock, 0..11).</summary>
        void CycleBegin(int slice, int day, double intervalFrames);

        /// <summary>One decoded trip with a route (pending movers without a path are not offered). cls indexes OdConst.AllClasses.</summary>
        void Offer(in OdTrip trip, int cls, Entity mover, DynamicBuffer<Game.Pathfind.PathElement> path);

        /// <summary>The cycle ended (completed = every group was visited) or was aborted (the recorder was switched off, a save was loaded, a fault).</summary>
        void CycleEnd(bool completed);

        /// <summary>A save was loaded or restored: entity ids are void.</summary>
        void Reset();
    }

    public sealed partial class OdRecorderSystem
    {
        /// <summary>The installed observer, or null (off). Set by the host, from the main thread.</summary>
        public static IOdPathObserver PathObserver;

        /// <summary>Faults of the observer; at ObserverFaultLimit it is uninstalled and the reason kept.</summary>
        public static int ObserverFaults;
        public static string ObserverDisabledReason;
        private const int ObserverFaultLimit = 8;

        private void ObserverFault(Exception ex, string where)
        {
            ObserverFaults++;
            if (ObserverFaults <= 3)
                Log.Error(ex, "OD path observer failed in " + where);
            if (ObserverFaults >= ObserverFaultLimit)
            {
                ObserverDisabledReason = "uninstalled after " + ObserverFaults + " faults, last in " + where + ": " + ex.GetType().Name + ": " + ex.Message;
                Log.Error("OD path observer " + ObserverDisabledReason);
                PathObserver = null;
            }
        }

        private void ObserverTick()
        {
            IOdPathObserver o = PathObserver;
            if (o == null)
                return;
            try { o.Tick(this); }
            catch (Exception ex) { ObserverFault(ex, "Tick"); }
        }

        private void ObserverCycleBegin()
        {
            IOdPathObserver o = PathObserver;
            if (o == null || _core.Cycle == null)
                return;
            try { o.CycleBegin(_core.Cycle.Slice, _core.Cycle.Day, _core.Settings.IntervalFrames); }
            catch (Exception ex) { ObserverFault(ex, "CycleBegin"); }
        }

        private void ObserverCycleEnd(bool completed)
        {
            IOdPathObserver o = PathObserver;
            if (o == null)
                return;
            try { o.CycleEnd(completed); }
            catch (Exception ex) { ObserverFault(ex, "CycleEnd"); }
        }

        private void ObserverReset()
        {
            IOdPathObserver o = PathObserver;
            if (o == null)
                return;
            try { o.Reset(); }
            catch (Exception ex) { ObserverFault(ex, "Reset"); }
        }

        private void ObserverOffer(in OdTrip trip, int cls, Entity mover, DynamicBuffer<Game.Pathfind.PathElement> path)
        {
            IOdPathObserver o = PathObserver;
            if (o == null)
                return;
            try { o.Offer(in trip, cls, mover, path); }
            catch (Exception ex) { ObserverFault(ex, "Offer"); }
        }
    }
}
