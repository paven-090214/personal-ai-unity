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
            public float cost;
            public bool weighed;
        }

        // The cheapest one is the first, and none is cheaper than the one at half its number.
        private readonly List<Option> options = new List<Option>();
        private readonly Rehearsal rehearsal;
        public int Count => options.Count;
        public Rehearsal Rehearsal => rehearsal;

        public WayChoice(Rehearsal rehearsal) => this.rehearsal = rehearsal;

        public void Clear() => options.Clear();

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

        // Goes through the best ways until one is allowed, or until the work for one frame is done. Then it goes on the next time.
        public Option Best(bool near, int work)
        {
            while (options.Count > 0 && work > 0)
            {
                var option = Take();
                if (!option.weighed)
                {
                    if (option.draft != null && option.draft.Blocked) continue;
                    work -= Weighing;
                    if (option.way == null)
                    {
                        option.way = option.draft.Draw();
                        if (option.way.Length > option.step.longest + 0.02f) continue;
                        option.travel = Mathf.Clamp(option.way.Length, option.travel, option.step.longest);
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
                    work -= Rehearsing;
                    if (!rehearsal.Allows(option.step, option.way, option.travel)) continue;
                    options.Clear();
                    return option;
                }
            }
            return null;
        }
    }
}
