using System;
using System.Collections.Generic;

namespace SSAAvionics
{
    // The previous part tree is authoritative. By the time KSP reports a split the two sides
    // of its joint can already belong to different vehicles. Only the side carrying the FC stays.
    internal sealed class SSAStructureLogic
    {
        [Flags]
        internal enum Role { Other = 0, Gear = 1, Engine = 2, Surface = 4, Body = 8, Release = 16 }

        [Flags]
        internal enum Cause { Detached = 1, Broken = 2, Died = 4, Command = 8 }

        internal struct Node
        {
            internal int Parent;
            internal Role Roles;
            internal double Mass;
            internal Cause Event;
            internal byte FollowUp;
        }

        private struct Totals
        {
            internal int Parts, Engines, Surfaces;
            internal double Mass;
            internal Role Roles;

            internal void Add(Node n)
            {
                Parts++;
                Mass += n.Mass;
                Roles |= n.Roles;
                if ((n.Roles & Role.Engine) != 0) Engines++;
                if ((n.Roles & Role.Surface) != 0) Surfaces++;
            }
        }

        private Dictionary<int, Node> _tree = new Dictionary<int, Node>();
        private Dictionary<int, Node> _next = new Dictionary<int, Node>();
        private readonly HashSet<int> _brokenRoots = new HashSet<int>();
        private Totals _before, _lost;
        private double _since = double.NegativeInfinity;
        private bool _recheck;
        internal int Count => _tree.Count;
        internal int LostCount => _lost.Parts;
        internal bool Pending { get; private set; }

        internal bool Signal(int id, Cause cause)
        {
            if (!_tree.TryGetValue(id, out Node n)) return false;
            n.Event |= cause;
            n.FollowUp = 2;
            _tree[id] = n;
            Pending = true;
            return true;
        }

        internal void Sample(int id, int parent, Role roles, double mass)
        {
            var sample = new Node { Parent = parent, Roles = roles, Mass = Math.Max(0, mass) };
            if (Pending && _tree.TryGetValue(id, out Node previous) && previous.FollowUp > 0)
            {
                // KSP can report a joint loss or commanded separation before it splits
                // vessel.parts. Keep the evidence with that part for two more scans.
                sample.Event = previous.Event;
                sample.FollowUp = (byte)(previous.FollowUp - 1);
                if (parent == 0) sample.Parent = previous.Parent;
                _recheck = true;
            }
            _next[id] = sample;
        }

        internal void SampleDying(int id)
        {
            // A DEAD parent can still be listed with its attached subtree this tick.
            // Retain the last connection until KSP removes it or the signal expires.
            if (_tree.TryGetValue(id, out Node n) && n.FollowUp > 0)
                Sample(id, n.Parent, n.Roles, n.Mass);
        }

        // Walk upwards only in the detached component. This also works after the craft tree was
        // rerooted at a docking port and the part at the cut on the cockpit side is the child.
        private int DetachedRoot(int id)
        {
            int remaining = _tree.Count;
            while (remaining-- > 0 && _tree.TryGetValue(id, out Node n) &&
                   n.Parent != 0 && _tree.ContainsKey(n.Parent) && !_next.ContainsKey(n.Parent))
                id = n.Parent;
            return id;
        }

        private void FindBreaks()
        {
            _brokenRoots.Clear();
            foreach (var pair in _tree)
            {
                Node child = pair.Value;
                if (!_tree.TryGetValue(child.Parent, out Node parent)) continue;
                bool stayed = _next.ContainsKey(pair.Key);
                if (stayed == _next.ContainsKey(child.Parent)) continue;
                Node missing = stayed ? parent : child;
                // KSP also fires decouple callbacks for a dying part's children. An intentional
                // separator only authorizes its own edge, never every change in a staging frame.
                if ((missing.Event & Cause.Command) != 0) continue;
                bool physical = (child.Event & Cause.Broken) != 0 || (missing.Event & Cause.Died) != 0;
                bool unexpected = (child.Event & Cause.Detached) != 0 &&
                    ((parent.Event | child.Event) & Cause.Command) == 0 &&
                    ((child.Roles | parent.Roles) & Role.Release) == 0;
                if (physical || unexpected) _brokenRoots.Add(DetachedRoot(stayed ? child.Parent : pair.Key));
            }
        }

        internal SSALoss Finish(int cockpit, double now)
        {
            bool same = _tree.ContainsKey(cockpit) && _next.ContainsKey(cockpit);
            if (!same || now < _since || now - _since > .8)
            {
                _before = _lost = default;
                _since = double.NegativeInfinity;
            }
            SSALoss result = SSALoss.None;
            if (same && Pending)
            {
                FindBreaks();
                if (_brokenRoots.Count > 0) result = Measure(now);
            }
            var previous = _tree;
            _tree = _next;
            _next = previous;
            _next.Clear();
            Pending = _recheck;
            _recheck = false;
            return result;
        }

        private SSALoss Measure(double now)
        {
            // Aggregate a cascade over a short window. An isolated lost engine, fin or wing
            // is a red event but must not disable the surviving aircraft's GPWS.
            bool first = _before.Parts == 0;
            if (first) _since = now;
            Totals delta = default;
            foreach (var pair in _tree)
            {
                if (first) _before.Add(pair.Value);
                if (_next.ContainsKey(pair.Key) || !_brokenRoots.Contains(DetachedRoot(pair.Key))) continue;
                delta.Add(pair.Value);
                _lost.Add(pair.Value);
            }
            bool mostParts = _lost.Parts >= 3 && _lost.Parts >= _before.Parts * .6;
            bool mostMass = _before.Mass > 0 && _lost.Mass >= _before.Mass * .6;
            bool propulsionLost = _before.Engines > 0 && _lost.Engines == _before.Engines;
            bool liftLost = _before.Surfaces > 0 && _lost.Surfaces >= _before.Surfaces * .75;
            bool frame = (_lost.Roles & (Role.Body | Role.Surface)) != 0;
            if ((mostParts || mostMass) && (liftLost && propulsionLost || frame && mostParts && mostMass))
                return SSALoss.Breakup;

            SSALoss result = SSALoss.None;
            if (delta.Engines != 0) result |= SSALoss.Engine;
            if ((delta.Roles & (Role.Surface | Role.Body)) != 0) result |= SSALoss.Structure;
            if ((delta.Roles & Role.Gear) != 0) result |= SSALoss.Gear;
            return result != SSALoss.None ? result : SSALoss.Equipment;
        }
    }
}
