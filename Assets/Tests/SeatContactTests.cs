#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PersonalAI.Character;
using PersonalAI.Diagnostics;
using PersonalAI.Interactions;
using UniVRM10;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // The measuring tool and the hair on a seat, with a doll of boxes. How the real Kei looks is checked separately.
    public sealed class SeatContactTests
    {
        private readonly List<Object> created = new List<Object>();
        private Seat seat;

        [SetUp]
        public void SetUp()
        {
            // The box for finding a way is much higher than the seat one can see.
            var sofa = Create("Sofa");
            var box = sofa.AddComponent<BoxCollider>();
            box.center = Vector3.up * 0.4f;
            box.size = new Vector3(1.6f, 0.8f, 0.8f);
            var visible = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(visible.GetComponent<Collider>());
            visible.transform.SetParent(sofa.transform, false);
            visible.transform.localPosition = Vector3.up * 0.16f;
            visible.transform.localScale = new Vector3(1.6f, 0.32f, 0.8f);
            var place = new GameObject("Seat");
            place.SetActive(false);
            place.transform.SetParent(sofa.transform, false);
            var approach = new GameObject("Approach").transform;
            approach.SetParent(place.transform, false);
            approach.localPosition = Vector3.forward * 0.75f;
            seat = place.AddComponent<Seat>();
            var fields = new SerializedObject(seat);
            fields.FindProperty("id").stringValue = "contact";
            fields.FindProperty("approach").objectReferenceValue = approach;
            // Registered a little too high. The real surface counts.
            fields.FindProperty("height").floatValue = 0.35f;
            fields.ApplyModifiedPropertiesWithoutUndo();
            place.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created) Object.DestroyImmediate(item);
            created.Clear();
        }

        private GameObject Create(string name)
        {
            var item = new GameObject(name);
            created.Add(item);
            return item;
        }

        private static Transform Bone(string name, Transform parent, Vector3 position)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(parent, false);
            bone.position = position;
            return bone;
        }

        // Only the bones a human avatar cannot do without.
        private GameObject Doll()
        {
            var doll = Create("Doll");
            var hips = Bone("Hips", doll.transform, new Vector3(0f, 0.9f, 0f));
            var spine = Bone("Spine", hips, new Vector3(0f, 1.1f, 0f));
            Bone("Head", spine, new Vector3(0f, 1.5f, 0f));
            foreach (int side in new[] { -1, 1 })
            {
                string name = side < 0 ? "Left" : "Right";
                var arm = Bone(name + "UpperArm", spine, new Vector3(side * 0.18f, 1.4f, 0f));
                arm = Bone(name + "LowerArm", arm, new Vector3(side * 0.42f, 1.4f, 0f));
                Bone(name + "Hand", arm, new Vector3(side * 0.65f, 1.4f, 0f));
                var leg = Bone(name + "UpperLeg", hips, new Vector3(side * 0.09f, 0.88f, 0f));
                leg = Bone(name + "LowerLeg", leg, new Vector3(side * 0.09f, 0.48f, 0f));
                Bone(name + "Foot", leg, new Vector3(side * 0.09f, 0.08f, 0f));
            }
            var all = doll.GetComponentsInChildren<Transform>();
            var avatar = AvatarBuilder.BuildHumanAvatar(doll, new HumanDescription
            {
                human = all.Skip(1).Select(b => new HumanBone { humanName = b.name, boneName = b.name, limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = all.Select(b => new SkeletonBone { name = b.name, position = b.localPosition, rotation = b.localRotation, scale = b.localScale }).ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f, armStretch = 0.05f, legStretch = 0.05f
            });
            created.Add(avatar);
            Assert.IsTrue(avatar.isValid && avatar.isHuman);
            doll.AddComponent<Animator>().avatar = avatar;
            return doll;
        }

        // A box that follows the hips. The skin is the mesh with a face.
        private void Skin(GameObject doll, string name, float bottom, Vector2 size, bool face)
        {
            var hips = doll.transform.Find("Hips");
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var mesh = Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(cube);
            created.Add(mesh);
            mesh.vertices = mesh.vertices.Select(v => new Vector3(v.x * size.x, bottom + (v.y + 0.5f) * 0.1f, v.z * size.y)).ToArray();
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1f }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { hips.worldToLocalMatrix };
            if (face) mesh.AddBlendShapeFrame("Smile", 100f, new Vector3[mesh.vertexCount], null, null);
            var item = new GameObject(name);
            item.transform.SetParent(doll.transform, false);
            var skin = item.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            skin.bones = new[] { hips };
        }

        [Test]
        public void MeasuresTheSkinOnTheRealSeat()
        {
            var doll = Doll();
            Skin(doll, "Clothes", 0.7f, new Vector2(0.4f, 0.4f), false);
            Skin(doll, "Body", 0.8f, new Vector2(0.2f, 0.1f), true);
            // The skin ends 8 mm below the real surface at 32 cm.
            doll.transform.position = Vector3.down * 0.488f;
            var contact = doll.AddComponent<SeatContact>();
            contact.Use(seat);
            contact.Measure();
            Assert.IsTrue(contact.Buttocks.Measured);
            Assert.AreEqual(0.008f, contact.Buttocks.Depth, 0.0002f);
            Assert.AreEqual(0f, contact.Buttocks.Lift);
            Assert.AreEqual(0.02f, contact.Buttocks.Area, 0.0002f);
            // Two centimetres higher it no longer touches, whatever the clothes do.
            doll.transform.position += Vector3.up * 0.02f;
            contact.Measure();
            Assert.AreEqual(0.012f, contact.Buttocks.Lift, 0.0002f);
            Assert.AreEqual(0f, contact.Buttocks.Depth);
            Assert.AreEqual(0f, contact.Buttocks.Area);
            // Beside the seat there is nothing to measure.
            doll.transform.position += Vector3.right * 3f;
            contact.Measure();
            Assert.IsFalse(contact.Buttocks.Measured);
        }

        [Test]
        public void TheContactViewLeavesNothingBehind()
        {
            var doll = Doll();
            Skin(doll, "Clothes", 0.7f, new Vector2(0.4f, 0.4f), false);
            Skin(doll, "Body", 0.8f, new Vector2(0.2f, 0.1f), true);
            var clothes = doll.transform.Find("Clothes").GetComponent<SkinnedMeshRenderer>();
            var furniture = seat.transform.parent.GetComponentInChildren<MeshRenderer>();
            var before = furniture.sharedMaterial;
            furniture.gameObject.layer = 4;
            var contact = doll.AddComponent<SeatContact>();
            contact.Use(seat);
            contact.Shown = true;
            Assert.IsTrue(clothes.forceRenderingOff);
            Assert.AreNotSame(before, furniture.sharedMaterial);
            contact.enabled = false;
            Assert.IsFalse(clothes.forceRenderingOff);
            Assert.AreSame(before, furniture.sharedMaterial);
            Assert.AreEqual(4, furniture.gameObject.layer);
        }
    }

    // Stands in for the springs, which set every joint anew before the hair is laid down.
    [DefaultExecutionOrder(11010)]
    public sealed class HangingStrand : MonoBehaviour
    {
        public List<Transform> joints = new List<Transform>();
        private void LateUpdate()
        {
            foreach (var joint in joints) joint.localRotation = Quaternion.identity;
        }
    }
}
#endif
