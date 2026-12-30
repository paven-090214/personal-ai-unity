using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    // Something in the room that an action can name by its ID. Things to use, such as a seat, build on it.
    public class SceneObject : MonoBehaviour
    {
        private static readonly List<SceneObject> objects = new List<SceneObject>();
        public static IReadOnlyList<SceneObject> All => objects;

        [SerializeField] private string id;
        [SerializeField, Tooltip("What the AI calls it.")] private string label;
        [SerializeField, Tooltip("Where Kei looks. Its own position when empty.")] private Transform sight;

        public string Id => id;
        public string Label => label;
        public virtual Vector3 SightPoint => sight ? sight.position : transform.position;
        // The way it faces, when it matters from which side Kei comes to it.
        public virtual Vector3? Front => null;
        // What is wrong with the way it is set up, or null.
        protected virtual string Problem => null;

        public static SceneObject Find(string id)
        {
            foreach (var item in objects)
                if (item.id == id) return item;
            return null;
        }

        // One that is set up wrongly is not registered.
        protected virtual void OnEnable()
        {
            var twin = Find(id);
            string problem = string.IsNullOrEmpty(id) ? "it has no ID" : twin ? $"{twin.name} already has the ID {id}" : Problem;
            if (problem == null) objects.Add(this);
            else Debug.LogError($"{name} was not registered: {problem}.", this);
        }

        protected virtual void OnDisable() => objects.Remove(this);
    }
}
