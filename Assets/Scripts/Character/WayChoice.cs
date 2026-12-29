using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Compares ways and the clips that walk them. What costs more is only taken when nothing cheaper is allowed, and whether a way
    // is allowed costs nothing: it has to stay clear of the furniture, and she of her own legs.
    internal sealed class WayChoice
    {
        // What a metre of furniture in front of her counts for when ways are compared.
        private const float CrowdCost = 8f;
        // How far she may turn while she hardly gets on, in degrees, and what more than that counts for.
        private const float LargestSpin = 8f, SpinCost = 1.5f;

        // One way for several clips.
        internal sealed class Draft
        {
            private readonly System.Func<StepPlan> plan;
            private bool known, clear;
            public Draft(System.Func<StepPlan> plan) => this.plan = plan;
            public StepPlan Draw() => plan();

            // Whether the furniture leaves room for it. How fast she walks makes no difference.
            public bool Clear(StepPlan way, bool near)
            {
                if (!known) clear = way.Clear(near);
                known = true;
                return clear;
            }

            public bool Blocked => known && !clear;
        }

        internal sealed class Option
        {
            // Only the cheapest ways are worked out.
            public Draft draft;
            public StepPlan way;
            // How much she slows down where she turns.
            public float care;
            public WalkTurnSet.Step step;
            // How far the clip walks, and how far along the route the way ends.
            public float travel, joined;
            // Where the first steps of a longer walk lead, and which way she then goes.
            public Pose to;
            public float cost;
            public bool weighed, rehearsed;
            // She turns far on it while she hardly gets on.
            public bool spins;
        }

        // The cheapest one is the first, and none is cheaper than the one at half its number.
        private readonly List<Option> options = new List<Option>();
        private readonly Rehearsal rehearsal;
        public int Count => options.Count;
        public Rehearsal Rehearsal => rehearsal;

        public WayChoice(Rehearsal rehearsal) => this.rehearsal = rehearsal;

        public void Clear()
        {
            options.Clear();
            spent = 0;
            Patient = false;
        }

        public void Add(Option option)
        {
            int i = options.Count;
            options.Add(option);
            for (; i > 0 && options[(i - 1) / 2].cost > option.cost; i = (i - 1) / 2) options[i] = options[(i - 1) / 2];
            options[i] = option;
        }

        private Option Take()
        {
            var first = options[0];
            var last = options[options.Count - 1];
            options.RemoveAt(options.Count - 1);
            int count = options.Count, i = 0;
            if (count == 0) return first;
            while (2 * i + 1 < count)
            {
                int next = 2 * i + 1;
                if (next + 1 < count && options[next + 1].cost < options[next].cost) next++;
                if (options[next].cost >= last.cost) break;
                options[i] = options[next];
                i = next;
            }
            options[i] = last;
            return first;
        }

        // What it costs to work a way out and to go through it, compared with each other.
        private const int Weighing = 1, Rehearsing = 5;
        // Good ways are among the cheapest ones. After so much work the rest is not worth looking at, while there are other ways to go.
        private const int MostWork = 2000;
        private const float Same = 0.12f, SameTurn = 20f;
        private int spent;
        // Whether all of them are looked at, because there is nothing else.
        public bool Patient { get; set; }

        // Leaves out what leads nearly to the same place.
        public void Drop(Pose place)
        {
            var others = options.FindAll(option => Vector3.Distance(option.to.position, place.position) > Same || Quaternion.Angle(option.to.rotation, place.rotation) > SameTurn);
            options.Clear();
            foreach (var other in others) Add(other);
        }

        // Goes through the best ways until one is allowed, or until the work for one frame is done. Then it goes on the next time.
        // Keep: another one may be asked for afterwards.
        public Option Best(bool near, int work, bool keep = false)
        {
            int before = spent + work;
            while (options.Count > 0 && work > 0)
            {
                if (!Patient && before - work > MostWork)
                {
                    var known = options.Find(other => other.rehearsed);
                    Clear();
                    return known;
                }
                var option = Take();
                if (!option.weighed)
                {
                    if (option.draft != null && option.draft.Blocked) continue;
                    work -= Weighing;
                    if (option.way == null)
                    {
                        option.way = option.draft.Draw();
                        if (option.way.Length > option.step.longest + 0.02f) continue;
                        // The first steps of a longer walk always have the same length.
                        if (option.step.walkOut < 0f) option.travel = Mathf.Clamp(option.way.Length, option.travel, option.step.longest);
                        if (!option.draft.Clear(option.way, near)) continue;
                        option.way.Ease(option.care);
                    }
                    else if (!option.way.Clear(near)) continue;
                    float width = 0f, strain = LegMotion.Strain(option.step, option.way, option.travel, ref width);
                    if (width > rehearsal.Widest) continue;
                    option.weighed = true;
                    option.cost += option.way.Crowded() * CrowdCost + strain;
                    Add(option);
                }
                else
                {
                    if (!option.rehearsed)
                    {
                        work -= Rehearsing;
                        if (!rehearsal.Allows(option.step, option.way, option.travel)) continue;
                        option.rehearsed = true;
                        // Turning on the spot is only better than not getting there at all.
                        if (rehearsal.Spin > LargestSpin)
                        {
                            option.spins = true;
                            option.cost += SpinCost;
                            Add(option);
                            continue;
                        }
                    }
                    if (keep) spent = before - work;
                    else Clear();
                    return option;
                }
            }
            spent = options.Count > 0 ? before - work : 0;
            return null;
        }
    }
}
