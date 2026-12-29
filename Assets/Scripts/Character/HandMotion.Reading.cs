using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // Reading what she holds, while she sits. BookHands moves the book and both arms meanwhile. Here is what it needs for that:
    // which edge of the book she holds, and by which one she holds it when it lies the right way round.
    public sealed partial class HandMotion
    {
        // An edge that lies further than this from her side cannot be held there, in degrees.
        private const float EdgeTolerance = 12f;
        private BookHands reader;
        // The grip by which she holds the book as she reads it.
        private int readingGrip;

        public BookStage BookStage => reader != null ? reader.Stage : BookStage.Shut;
        public bool Reading => reader != null && reader.Active;
        // What her eyes follow in the book, or null.
        public Vector3? ReadingSight => Reading && Held ? reader.Sight : (Vector3?)null;

        // Turns the book on her lap until she can read it, and opens it. Returns why that is not possible, or null.
        public string OpenBook()
        {
            if (!Ready || !sitting || sitting.Stage != SitStage.Seated) return "NotSitting";
            if (!Held) return "NotHolding";
            if (!item.TryGetComponent<Book>(out var book) || !book.Ready || item.Carry != CarryStyle.Hanging) return "NotReadable";
            if (Reading) return "AlreadyReading";
            float wanted = -Heading(book.Binding.rotation * Vector3.forward), least = EdgeTolerance;
            readingGrip = -1;
            for (int i = 0; i < item.Grips.Count; i++)
            {
                var way = item.Grips[i];
                if (way.kind != GripKind.Edge || (way.hand & (arm.Left ? GripHand.Left : GripHand.Right)) == 0) continue;
                float off = Mathf.Abs(Mathf.DeltaAngle(OnLap(way), wanted));
                if (off >= least) continue;
                least = off;
                readingGrip = i;
            }
            if (readingGrip < 0) return "NotReadable";
            reader.Begin(book, arm.Left, Mathf.DeltaAngle(-90f * arm.Side - Heading(flat.rotation * Vector3.forward), wanted));
            return null;
        }

        // How the foot of the book is turned on her lap, seen from the body, when she holds it like that.
        private float OnLap(Grip way) => -90f * arm.Side - Heading(item.Foot.See(new Pose(way.palm.position, way.palm.rotation)).rotation * Vector3.forward);
        private static float Heading(Vector3 way) => Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;

        public bool TurnLeaf() => Reading && reader.TurnLeaf();
        public bool LeafAsked => Reading && reader.LeafAsked;

        // Shuts the book, now or as soon as the leaf has been turned. Then she carries it on her lap as before.
        public void ShutBook()
        {
            if (Reading) reader.Shut();
        }

        private void GoOnReading()
        {
            if (!Reading) return;
            if (!reader.Lasts)
            {
                // It is only a thing in her hand now. She carries that on from where it is.
                reader.Drop();
                mend = true;
                return;
            }
            // She gets up. Whatever made her do that, the book has to be shut by then.
            if (sitting.Stage != SitStage.Seated) reader.Shut();
            reader.Advance();
            if (!reader.Turned) return;
            reader.Settle();
            if (plan.Grip == readingGrip) return;
            plan.Grip = readingGrip;
            grip = item.Grips[readingGrip];
            flat = plan.Flat = item.Foot.See(new Pose(grip.palm.position, grip.palm.rotation));
            arm.Fingers.Fit(item, grip, Foot(ReachPath.CarriedSlope(grip.kind)));
        }

        private void ShowReading(Hold hand)
        {
            // An arm that does not get to her lap carries the book where it gets to, as it does without reading.
            arm.Reach(hand.palm, body.rotation * hand.pole, hand.own);
            var palm = arm.Palm;
            reader.Place(new BookHands.Held { palm = palm, pole = hand.pole, own = hand.own }, palm.In(Foot(slope)), sitting.Stage == SitStage.Seated);
            shown = Seen(new Hold { palm = arm.Palm, pole = hand.pole, own = 1f });
        }
    }
}
