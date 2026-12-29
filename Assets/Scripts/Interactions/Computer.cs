using UnityEngine;

namespace PersonalAI.Interactions
{
    // A computer on a desk: a display to look at, a keyboard and a mouse. It is a child of what it stands on. Kei uses it from a seat
    // that rolls. What she writes is decided somewhere else. Here it is only shown that she writes.
    public sealed class Computer : SceneObject
    {
        // Pixels of the picture, how high a line is, the empty edge around the lines, and the size of a letter.
        private const int Wide = 256, High = 144, Line = 12, Edge = 14, Letter = 5, Tall = 7;
        // How far before the display the picture is, in metres.
        private const float Before = 0.0015f;
        private static readonly Color32 Paper = new Color32(44, 56, 92, 255), Pointer = new Color32(255, 255, 255, 255);
        private static readonly Color32[] Inks =
        {
            new Color32(150, 200, 255, 255), new Color32(240, 170, 190, 255), new Color32(170, 230, 190, 255), new Color32(225, 225, 235, 255)
        };

        [SerializeField, Tooltip("Middle of the display. Z points out of it.")] private Transform screen;
        [SerializeField, Tooltip("Width and height of the display, in metres.")] private Vector2 screenSize = new Vector2(0.62f, 0.34f);
        [SerializeField, Tooltip("Middle of the top of the keyboard. Z points away from whoever types.")] private Transform keyboard;
        [SerializeField, Tooltip("Width and depth of the keyboard, in metres.")] private Vector2 keyboardSize = new Vector2(0.44f, 0.15f);
        [SerializeField, Tooltip("The mouse itself. It is moved.")] private Transform mouse;
        [SerializeField, Tooltip("On what the mouse lies, below its middle. Z points away from the hand. A child of the mouse.")] private Transform mouseFoot;
        [SerializeField, Tooltip("Width, height and length of the mouse, in metres.")] private Vector3 mouseSize = new Vector3(0.061f, 0.017f, 0.078f);
        [SerializeField, Min(0f), Tooltip("How far the mouse can be moved to each side, in metres.")] private float mouseRoom = 0.03f;
        [SerializeField, Min(0f), Tooltip("Free height for the legs under the desk, in metres.")] private float legRoom = 0.65f;

        private Texture2D picture;
        private Material glow;
        private GameObject shown;
        private Pose home;
        private Color32[] dots;
        private Vector2Int caret;
        private Vector2 pointer = new Vector2(0.6f, 0.5f);
        private int word, ink;
        private bool dirty;

        public override Vector3 SightPoint => screen ? screen.position : base.SightPoint;
        public Pose Screen => new Pose(screen.position, screen.rotation);
        public Pose Keyboard => new Pose(keyboard.position, keyboard.rotation);
        public Vector2 KeyboardSize => keyboardSize;
        public Pose Mouse => new Pose(mouseFoot.position, mouseFoot.rotation);
        public Vector3 MouseSize => mouseSize;
        public float MouseRoom => mouseRoom;
        public float LegRoom => legRoom;
        // On while somebody uses it.
        public bool On { get; private set; }
        // How many keys have been hit and how often the mouse was clicked since it was switched on.
        public int Keys { get; private set; }
        public int Clicks { get; private set; }

        protected override string Problem => !screen || !keyboard || !mouse || !mouseFoot ? "a part of it is missing" :
            Vector3.Angle(keyboard.up, Vector3.up) > 15f ? "its keyboard does not lie flat" :
            !mouseFoot.IsChildOf(mouse) ? "the foot of the mouse does not move with it" : null;

        public static new Computer Find(string id) => SceneObject.Find(id) as Computer;

        // Where the writing goes on, or where the pointer is.
        public Vector3 Written => OnScreen(new Vector2((Edge + caret.x) / (float)Wide, 1f - (Edge + caret.y * Line) / (float)High));
        public Vector3 Pointed => OnScreen(pointer);
        private Vector3 OnScreen(Vector2 share) => screen.position + screen.rotation * new Vector3((0.5f - share.x) * screenSize.x, (share.y - 0.5f) * screenSize.y, 0f);

        public void Switch(bool on)
        {
            if (On == on) return;
            On = on;
            if (!on)
            {
                Clear();
                return;
            }
            home = new Pose(mouse.localPosition, mouse.localRotation);
            Keys = Clicks = word = ink = 0;
            caret = Vector2Int.zero;
            Draw();
        }

        public void Hit(bool space)
        {
            if (!On) return;
            Keys++;
            word = space ? 0 : word + 1;
            if (space) ink = (ink * 5 + Keys) % Inks.Length;
            else if (dots != null)
                for (int y = 0; y < Tall; y++)
                    for (int x = 0; x < Letter - 1; x++) dots[(High - 1 - Edge - caret.y * Line - y) * Wide + Edge + caret.x + x] = Inks[ink];
            caret.x += Letter;
            // Lines end after a word, and not all in the same place.
            if (caret.x > Wide - Edge * 2 - Letter || space && caret.x > Wide * (0.45f + 0.1f * (caret.y % 5))) NextLine();
            dirty = true;
        }

        private void NextLine()
        {
            caret = new Vector2Int(caret.y % 3 * Letter * 2, caret.y + 1);
            if (Edge * 2 + caret.y * Line < High || dots == null) return;
            // The page moves up.
            caret.y--;
            for (int y = High - 1; y >= 0; y--)
                for (int x = 0; x < Wide; x++) dots[y * Wide + x] = y >= Line + Edge && y < High - Edge + Line ? dots[(y - Line) * Wide + x] : Paper;
        }

        public void Click()
        {
            if (On) Clicks++;
        }

        // Moves the mouse on the desk by so much to the right and away from the hand, seen from where it lay.
        public void MoveMouse(Vector2 way)
        {
            if (!On) return;
            mouse.localPosition = home.position;
            mouse.position += mouseFoot.rotation * new Vector3(way.x, 0f, way.y);
            pointer = new Vector2(0.6f, 0.5f) + way / Mathf.Max(0.001f, mouseRoom) * 0.3f;
            dirty = true;
        }

        private void LateUpdate()
        {
            if (!dirty || !picture) return;
            dirty = false;
            picture.SetPixels32(dots);
            int left = (int)(pointer.x * Wide), top = (int)(pointer.y * High);
            for (int y = 0; y < 9; y++)
                for (int x = 0; x <= Mathf.Min(y, 8 - y / 2); x++)
                    if (left + x >= 0 && left + x < Wide && top - y >= 0 && top - y < High) picture.SetPixel(left + x, top - y, Pointer);
            picture.Apply(false);
        }

        private void Draw()
        {
            dots = new Color32[Wide * High];
            for (int i = 0; i < dots.Length; i++) dots[i] = Paper;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader) return;
            picture = new Texture2D(Wide, High, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            glow = new Material(shader) { mainTexture = picture };
            shown = GameObject.CreatePrimitive(PrimitiveType.Quad);
            shown.name = "Picture";
            Destroy(shown.GetComponent<Collider>());
            shown.GetComponent<MeshRenderer>().sharedMaterial = glow;
            // A quad is seen from behind its Z axis.
            shown.transform.SetPositionAndRotation(screen.position + screen.forward * Before, screen.rotation * Quaternion.Euler(0f, 180f, 0f));
            shown.transform.localScale = new Vector3(screenSize.x, screenSize.y, 1f);
            shown.transform.SetParent(screen, true);
            dirty = true;
        }

        private void Clear()
        {
            if (mouse) mouse.SetLocalPositionAndRotation(home.position, home.rotation);
            if (shown) Destroy(shown);
            if (glow) Destroy(glow);
            if (picture) Destroy(picture);
            dots = null;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            Switch(false);
        }
    }
}
