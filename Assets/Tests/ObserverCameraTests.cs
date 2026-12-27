#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PersonalAI.Observation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Watches an empty object in a plain room with boxes, without the purchased models.
    public sealed class ObserverCameraTests
    {
        private readonly List<Object> created = new List<Object>();
        private ObserverCamera observer;
        private Camera view;
        private Transform target;
        private Transform furniture;
        private BoxCollider floor;
        private static readonly Vector3 FixedPlace = new Vector3(-4f, 2.1f, -4f);

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = 1f / 60f;
            floor = Create("Floor").AddComponent<BoxCollider>();
            floor.transform.position = new Vector3(0f, -0.05f, 0f);
            floor.size = new Vector3(10f, 0.1f, 10f);
            furniture = Create("Furniture").transform;
            target = Create("Target").transform;
        }

        // Furniture has to be in place before this.
        private void StartCamera()
        {
            var item = Create("Camera");
            item.SetActive(false);
            item.transform.SetPositionAndRotation(FixedPlace, Quaternion.Euler(11f, 45f, 0f));
            view = item.AddComponent<Camera>();
            view.fieldOfView = 59f;
            observer = item.AddComponent<ObserverCamera>();
            var fields = new SerializedObject(observer);
            fields.FindProperty("target").objectReferenceValue = target;
            fields.FindProperty("room").objectReferenceValue = floor;
            fields.FindProperty("surroundings").objectReferenceValue = furniture;
            fields.ApplyModifiedPropertiesWithoutUndo();
            item.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            foreach (var item in created) Object.DestroyImmediate(item);
            created.Clear();
        }

        private GameObject Create(string name)
        {
            var item = new GameObject(name);
            created.Add(item);
            return item;
        }

        private void Box(Vector3 center, Vector3 size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.SetParent(furniture, false);
            box.transform.position = center;
            box.transform.localScale = size;
        }

        private IEnumerator Settle()
        {
            float end = Time.time + 10f;
            yield return null;
            while (observer.InTransition && Time.time < end) yield return null;
            Assert.IsFalse(observer.InTransition, "The change did not finish in time.");
        }

        private void AssertWholeBodyVisible()
        {
            Physics.SyncTransforms();
            foreach (float height in new[] { 0.1f, 0.9f, 1.7f })
            {
                var point = target.position + Vector3.up * height;
                var place = view.WorldToViewportPoint(point);
                Assert.Greater(place.z, 0f);
                Assert.That(place.x, Is.InRange(0.05f, 0.95f));
                Assert.That(place.y, Is.InRange(0.05f, 0.95f));
                Assert.IsFalse(Physics.Linecast(view.transform.position, point), $"Hidden at {height} m.");
            }
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ReturnsToTheFixedView()
        {
            StartCamera();
            yield return null;
            Assert.AreEqual(FixedPlace, view.transform.position);
            var rotation = view.transform.rotation;
            observer.Show(CameraMode.Follow);
            yield return Settle();
            Assert.Greater(Vector3.Distance(FixedPlace, view.transform.position), 1f);
            AssertWholeBodyVisible();
            observer.Show(CameraMode.Fixed);
            yield return Settle();
            yield return null;
            Assert.AreEqual(FixedPlace, view.transform.position);
            Assert.AreEqual(rotation, view.transform.rotation);
            Assert.AreEqual(59f, view.fieldOfView);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ChangesSmoothlyEvenHalfway()
        {
            target.position = new Vector3(3f, 0f, 2f);
            StartCamera();
            yield return null;
            var position = view.transform.position;
            var rotation = view.transform.rotation;
            var velocity = Vector3.zero;
            float spin = 0f;
            for (int i = 0; i < 600; i++)
            {
                if (i == 0 || i == 160) observer.Show(CameraMode.Follow);
                if (i == 80) observer.Show(CameraMode.Fixed);
                yield return null;
                var next = (view.transform.position - position) / Time.deltaTime;
                float turned = Quaternion.Angle(rotation, view.transform.rotation) / Time.deltaTime;
                // A jump of 1.5 cm or half a degree in one frame would exceed these.
                Assert.Less(Vector3.Distance(next, velocity), 0.9f, $"Frame {i}");
                Assert.Less(Mathf.Abs(turned - spin), 30f, $"Frame {i}");
                var middle = view.WorldToViewportPoint(target.position + Vector3.up * 0.9f);
                Assert.That(middle.x, Is.InRange(0f, 1f));
                Assert.That(middle.y, Is.InRange(0f, 1f));
                position = view.transform.position;
                rotation = view.transform.rotation;
                velocity = next;
                spin = turned;
            }
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator LooksPastFurniture()
        {
            // Tall shelves on the side of the fixed camera and on the right.
            Box(new Vector3(-0.9f, 1.2f, -0.9f), new Vector3(1.4f, 2.4f, 1.4f));
            Box(new Vector3(1.6f, 1.2f, 0f), new Vector3(0.4f, 2.4f, 2f));
            StartCamera();
            yield return null;
            // The frame may have had no physics step to pick up the new boxes.
            Physics.SyncTransforms();
            Assert.IsTrue(Physics.Linecast(FixedPlace, target.position + Vector3.up));
            observer.Show(CameraMode.Follow);
            yield return Settle();
            AssertWholeBodyVisible();
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FollowsBehindFurnitureInsideTheRoom()
        {
            Box(new Vector3(0f, 1.2f, 0f), new Vector3(2f, 2.4f, 0.4f));
            target.position = new Vector3(-3f, 0f, 1.2f);
            StartCamera();
            yield return null;
            observer.Show(CameraMode.Follow);
            yield return Settle();
            var inside = floor.bounds;
            inside.Expand(new Vector3(0f, 10f, 0f));
            var goal = new Vector3(4.5f, 0f, 4.5f);
            while (target.position != goal)
            {
                var next = Vector3.MoveTowards(target.position, goal, 0.93f * Time.deltaTime);
                target.position = next;
                yield return null;
                Assert.AreEqual(next, target.position);
                Assert.IsTrue(inside.Contains(view.transform.position));
            }
            float end = Time.time + 4f;
            while (Time.time < end) yield return null;
            AssertWholeBodyVisible();
        }
    }
}
#endif
