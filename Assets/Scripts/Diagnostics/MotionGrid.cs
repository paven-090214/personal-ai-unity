using UnityEngine;
using UnityEngine.Rendering;

namespace PersonalAI.Diagnostics
{
    // The grid stays in world space so each square measures 25 cm.
    internal sealed class MotionGrid
    {
        private readonly GameObject floor;
        private readonly Material material;
        private readonly Texture2D texture;

        public MotionGrid(Vector3 origin, bool extended, bool collision = true)
        {
            floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Motion grid";
            floor.layer = 30;
            floor.transform.position = origin;
            if (extended) floor.transform.localScale = new Vector3(3f, 1f, 3f);
            if (!extended || !collision) Object.Destroy(floor.GetComponent<Collider>());
            var renderer = floor.GetComponent<Renderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            texture = new Texture2D(64, 64, TextureFormat.RGB24, true);
            var pixels = new Color32[64 * 64];
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    pixels[y * 64 + x] = x < 2 || y < 2
                        ? new Color32(77, 92, 109, 255)
                        : new Color32(183, 195, 208, 255);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetTexture("_BaseMap", texture);
            material.SetTextureScale("_BaseMap", Vector2.one * (extended ? 120f : 40f));
            material.SetFloat("_Smoothness", 0f);
            renderer.sharedMaterial = material;
            renderer.enabled = false;
        }

        public void Show(bool visible) => floor.GetComponent<Renderer>().enabled = visible;

        public void Dispose()
        {
            Object.Destroy(floor);
            Object.Destroy(texture);
            Object.Destroy(material);
        }
    }
}
