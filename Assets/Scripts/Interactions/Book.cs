using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    // A book that opens. The model in the room is one solid piece, so its covers, its pages and the leaf that is being turned are
    // drawn here instead, in the size and the colours of that model. It only knows how it looks. Who holds it moves it.
    // Seen from the middle of its spine: X to the right page, Y away from the covers, Z to the top of the page. It lies on its back
    // cover while it is shut, with the spine to the left.
    [RequireComponent(typeof(Grabbable))]
    public sealed class Book : MonoBehaviour
    {
        [SerializeField, Tooltip("At the spine, in the middle of the underside. X to the open side, Y to the front cover, Z to the top of the page.")] private Transform binding;
        [SerializeField, Tooltip("What the closed model is drawn with.")] private Material cover;
        [SerializeField, Tooltip("What the pages are drawn with, without the print. Better one that the light does not change: she reads with the page in the shade.")] private Material sheets;
        [SerializeField, Tooltip("Where the spine is on that picture. The covers have the colours of its sides.")] private Rect spinePicture = new Rect(0f, 0f, 1f, 1f);
        [SerializeField, Min(0.0005f), Tooltip("Thickness of the covers, in metres.")] private float board = 0.003f;
        [SerializeField, Min(0f), Tooltip("How far the covers reach past the pages, in metres.")] private float margin = 0.005f;
        [SerializeField, Min(2)] private int leaves = 120;
        [SerializeField, Min(0), Tooltip("Where the bookmark is: how many leaves lie on the left.")] private int page = 40;

        // By how many degrees each side stays up when the book is open.
        private const float Rise = 9f;
        // How far the pages swell beside the gutter, and how deep that is.
        private const float Swell = 0.005f, Gutter = 0.004f;
        // The tip of a leaf goes ahead of the part at the spine by this much.
        private const float Ahead = 0.75f;
        private const int Parts = 14;
        // The pictures of the pages lie side by side.
        private const int Pictures = 4, PageWide = 256, PageHigh = 320;

        private Grabbable item;
        // The model of the shut book, if that was to be seen. It is hidden as long as the pages are drawn.
        private MeshRenderer solid;
        private Pose fromFoot;
        private float wide, thick, high;
        private Transform drawn;
        private Mesh mesh;
        private Material paper;
        private Texture2D print;
        private readonly List<Vector3> points = new List<Vector3>(), normals = new List<Vector3>();
        private readonly List<Vector2> pictures = new List<Vector2>();
        private readonly List<int>[] faces = { new List<int>(), new List<int>() };
        private readonly Vector2[] right = new Vector2[Parts + 1], left = new Vector2[Parts + 1], leaf = new Vector2[Parts + 1];
        private float shown = -1f, shownLeaf = -1f;
        private int shownPage = -1;

        public Grabbable Item => item;
        // The binding of the closed book, seen from its foot.
        public Pose Binding => fromFoot;
        public Vector3 Size => new Vector3(wide, thick, high);
        // 0 shut, 1 open.
        public float Open { get; private set; }
        public int Page => page;
        public int Leaves => leaves;
        public bool HasNext => page < leaves - 1;

        private void Awake()
        {
            item = GetComponent<Grabbable>();
            solid = GetComponent<MeshRenderer>();
            if (!cover && solid) cover = solid.sharedMaterial;
            if (!binding || !cover) return;
            var foot = item.Foot;
            var back = Quaternion.Inverse(foot.rotation);
            fromFoot = new Pose(back * (binding.position - foot.position), back * binding.rotation);
            // Its size is given along the foot, and the binding is a quarter turn off that or not.
            var across = fromFoot.rotation * Vector3.right;
            bool turned = Mathf.Abs(across.z) > Mathf.Abs(across.x);
            wide = turned ? item.Size.z : item.Size.x;
            high = turned ? item.Size.x : item.Size.z;
            thick = item.Size.y;
            page = Mathf.Clamp(page, 1, leaves - 1);
            drawn = new GameObject("Pages").transform;
            drawn.SetParent(transform, false);
            drawn.gameObject.layer = gameObject.layer;
            mesh = new Mesh { name = "Book" };
            mesh.MarkDynamic();
            drawn.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = drawn.gameObject.AddComponent<MeshRenderer>();
            print = Print();
            paper = new Material(sheets ? sheets : cover) { mainTexture = print };
            renderer.sharedMaterials = new[] { cover, paper };
            if (solid)
            {
                renderer.shadowCastingMode = solid.shadowCastingMode;
                renderer.receiveShadows = solid.receiveShadows;
                renderer.renderingLayerMask = solid.renderingLayerMask;
                if (!solid.enabled) solid = null;
            }
            // Nothing has moved it yet, and it may not know how to move by itself so early.
            var size = transform.lossyScale;
            drawn.localScale = new Vector3(1f / size.x, 1f / size.y, 1f / size.z);
            drawn.gameObject.SetActive(false);
        }

        // Only while this is on does it look like a book that opens. It is shut then, whatever it was before.
        private void OnEnable()
        {
            if (!drawn) return;
            drawn.SetPositionAndRotation(binding.position, binding.rotation);
            Open = 0f;
            Draw(0f, -1f);
            Swap(true);
        }

        private void OnDisable()
        {
            Open = 0f;
            Swap(false);
        }

        private void Swap(bool opens)
        {
            if (drawn) drawn.gameObject.SetActive(opens);
            if (solid) solid.enabled = !opens;
        }

        private void OnDestroy()
        {
            if (drawn) Destroy(drawn.gameObject);
            if (mesh) Destroy(mesh);
            if (paper) Destroy(paper);
            if (print) Destroy(print);
        }

        public bool Ready => isActiveAndEnabled && binding && mesh;

        // Shuts it where its foot is.
        public void Shut()
        {
            if (Ready) Show(Shut(item.Foot), 0f, -1f);
        }

        // Where the middle of the spine is when the book is shut and its foot is there.
        public Pose Shut(Pose foot) => new Pose(foot.position + foot.rotation * fromFoot.position, foot.rotation * fromFoot.rotation);

        // The middle of its spine there, this far open. Turning: from 0 to 1 a leaf goes from the right to the left, below 0 there is none.
        // The foot goes with the back cover.
        public void Show(Pose spine, float open, float turning)
        {
            Open = open;
            var half = Half(false, open);
            var back = spine.rotation * half.rotation * Quaternion.Inverse(fromFoot.rotation);
            item.MoveTo(new Pose(spine.position + spine.rotation * half.position - back * fromFoot.position, back));
            drawn.SetPositionAndRotation(spine.position, spine.rotation);
            if (open != shown || turning != shownLeaf || page != shownPage) Draw(open, turning);
        }

        // The leaf that was turned lies on the left now.
        public void Next() => page = Mathf.Min(page + 1, leaves - 1);

        // How thick one side is with its cover.
        public float Thickness(bool leftSide) => board + (thick - 2f * board) * (leftSide ? page : leaves - page) / leaves;

        // The hinge of a cover. Y points from the cover to its pages, and X to the right.
        public Pose Half(bool leftSide, float open)
        {
            Hinges(open, out var first, out var second, out _, out float a, out float b);
            return leftSide ? Turned(second, b - 180f) : Turned(first, a);
        }

        // The front of the book from its other side: it lies on its pages, X points to its open edge and Y to its cover.
        public Pose Front(float open)
        {
            Hinges(open, out _, out var second, out _, out _, out float b);
            return Turned(second + new Vector2(Sin(b), -Cos(b)) * Thickness(true), b);
        }

        // The outer edge of the leaf that is being turned. X goes on where the paper ends, and Y is the side that was on top.
        public Pose LeafEdge(float turning)
        {
            Shape(1f);
            Bend(turning);
            var along = leaf[Parts] - leaf[Parts - 1];
            return Turned(leaf[Parts], Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);
        }

        // A point of a page of the open book: from its left to its right edge and from its bottom to its top, from 0 to 1.
        public Vector3 Point(bool leftPage, float across, float up)
        {
            Shape(Open);
            float from = (leftPage ? 1f - across : across) * Parts;
            int i = Mathf.Clamp((int)from, 0, Parts - 1);
            var line = leftPage ? left : right;
            var at = Vector2.Lerp(line[i], line[i + 1], from - i);
            return new Vector3(at.x, at.y, (up - 0.5f) * (high - 2f * margin));
        }

        private static Pose Turned(Vector2 place, float degrees) => new Pose(place, Quaternion.AngleAxis(degrees, Vector3.forward));
        private static float Sin(float degrees) => Mathf.Sin(degrees * Mathf.Deg2Rad);
        private static float Cos(float degrees) => Mathf.Cos(degrees * Mathf.Deg2Rad);
        private static Vector2 Way(float degrees) => new Vector2(Cos(degrees), Sin(degrees));

        // Where the covers hang on the spine, how they are turned, and where the pages part.
        private void Hinges(float open, out Vector2 first, out Vector2 second, out Vector2 parting, out float a, out float b)
        {
            a = Rise * open;
            b = (180f - Rise) * open;
            float spine = 90f + 90f * open;
            first = new Vector2(thick * 0.5f * open, 0f);
            second = first + Way(spine) * thick;
            parting = first + Way(spine) * Thickness(false) + new Vector2(Sin(spine), -Cos(spine)) * (board + Gutter * open);
        }

        // The lines of the two pages on top, from the gutter to the edge.
        private void Shape(float open)
        {
            Hinges(open, out var first, out var second, out var parting, out float a, out float b);
            Side(right, parting, first, Way(a), new Vector2(-Sin(a), Cos(a)), Thickness(false), open);
            Side(left, parting, second, Way(b), new Vector2(Sin(b), -Cos(b)), Thickness(true), open);
        }

        private void Side(Vector2[] line, Vector2 parting, Vector2 hinge, Vector2 along, Vector2 up, float above, float open)
        {
            float length = wide - margin;
            Vector2 one = hinge + along * (length * 0.12f) + up * (above + Swell * open), two = hinge + along * (length * 0.45f) + up * (above + Swell * 0.4f * open),
                end = hinge + along * length + up * above;
            for (int i = 0; i <= Parts; i++)
            {
                float t = i / (float)Parts, s = 1f - t;
                line[i] = parting * (s * s * s) + one * (3f * s * s * t) + two * (3f * s * t * t) + end * (t * t * t);
            }
        }

        // Every part of the leaf goes from the way it has on the right to the one it has on the left, those further out first.
        private void Bend(float turning)
        {
            var at = leaf[0] = right[0];
            for (int i = 0; i < Parts; i++)
            {
                Vector2 from = right[i + 1] - right[i], to = left[i + 1] - left[i];
                float gone = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(turning * (1f + Ahead) - Ahead * (1f - (i + 0.5f) / Parts)));
                float begin = Mathf.Atan2(from.y, from.x) * Mathf.Rad2Deg, end = Mathf.Atan2(to.y, to.x) * Mathf.Rad2Deg;
                if (end < 0f) end += 360f;
                at += Way(Mathf.Lerp(begin, end, gone)) * Mathf.Lerp(from.magnitude, to.magnitude, gone);
                leaf[i + 1] = at;
            }
        }

        private void Draw(float open, float turning)
        {
            shown = open;
            shownLeaf = turning;
            shownPage = page;
            points.Clear();
            normals.Clear();
            pictures.Clear();
            faces[0].Clear();
            faces[1].Clear();
            Hinges(open, out var first, out var second, out _, out float a, out float b);
            float spine = 90f + 90f * open;
            Vector2 up = new Vector2(-Sin(a), Cos(a)), down = new Vector2(Sin(b), -Cos(b)), inside = new Vector2(Sin(spine), -Cos(spine));
            var picture = spinePicture;
            float middle = picture.center.y;
            Board(first, Way(a), up, wide, new Vector2(picture.xMax, middle), new Vector2(picture.xMax, middle));
            Board(second, Way(b), down, wide, new Vector2(picture.xMin, middle), new Vector2(picture.xMin, middle));
            Board(first, Way(spine), inside, thick, new Vector2(picture.xMax, picture.yMin), new Vector2(picture.xMin, picture.yMax));

            Shape(open);
            bool turns = turning >= 0f;
            Block(right, first + up * board, Way(a), 2 * page + (turns ? 2 : 0), false);
            Block(left, second + down * board, Way(b), 2 * page - 1, true);
            if (turns)
            {
                Bend(turning);
                Sheet(leaf, 2 * page, false);
                Sheet(leaf, 2 * page + 1, true);
            }
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, pictures);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(faces[0], 0);
            mesh.SetTriangles(faces[1], 1);
            mesh.RecalculateBounds();
        }

        // Four corners in the plane across the spine, drawn from one end of the book to the other as a closed box.
        private void Board(Vector2 from, Vector2 along, Vector2 inwards, float length, Vector2 pictureFrom, Vector2 pictureTo)
        {
            float z = high * 0.5f;
            Vector2 a = from, b = from + along * length, c = b + inwards * board, d = a + inwards * board;
            var edge = new Vector2(pictureFrom.x, pictureFrom.y);
            // The outside shows the picture, all other sides only its edge.
            Quad(0, V(a, -z), V(b, -z), V(b, z), V(a, z), -inwards, new Vector2(pictureFrom.x, pictureFrom.y), new Vector2(pictureTo.x, pictureFrom.y), pictureTo, new Vector2(pictureFrom.x, pictureTo.y));
            Quad(0, V(d, -z), V(c, -z), V(c, z), V(d, z), inwards, edge, edge, edge, edge);
            Quad(0, V(b, -z), V(c, -z), V(c, z), V(b, z), along, edge, edge, edge, edge);
            Quad(0, V(a, -z), V(d, -z), V(d, z), V(a, z), -along, edge, edge, edge, edge);
            Quad(0, V(a, -z), V(b, -z), V(c, -z), V(d, -z), Vector3.back, edge, edge, edge, edge);
            Quad(0, V(a, z), V(b, z), V(c, z), V(d, z), Vector3.forward, edge, edge, edge, edge);
        }

        private static Vector3 V(Vector2 at, float z) => new Vector3(at.x, at.y, z);

        // All pages of one side: the one on top, and the edges of the others.
        private void Block(Vector2[] line, Vector2 hinge, Vector2 along, int number, bool leftSide)
        {
            Sheet(line, number, leftSide);
            float z = high * 0.5f - margin, length = wide - margin;
            var blank = Blank;
            for (int i = 0; i < Parts; i++)
            {
                Vector2 a = Vector2.Lerp(line[0], hinge, i == 0 ? 1f : 0f), below = hinge + along * (length * i / Parts), next = hinge + along * (length * (i + 1) / Parts);
                if (i == 0) below = a;
                Quad(1, V(below, -z), V(next, -z), V(line[i + 1], -z), V(line[i], -z), Vector3.back, blank, blank, blank, blank);
                Quad(1, V(below, z), V(next, z), V(line[i + 1], z), V(line[i], z), Vector3.forward, blank, blank, blank, blank);
            }
            var end = hinge + along * length;
            Quad(1, V(end, -z), V(line[Parts], -z), V(line[Parts], z), V(end, z), along, blank, blank, blank, blank);
        }

        private Vector2 Blank => new Vector2(0.004f, 0.5f);

        // One side of a sheet of paper.
        private void Sheet(Vector2[] line, int number, bool leftSide)
        {
            float z = high * 0.5f - margin, from = Mathf.Repeat(number, Pictures) / Pictures, size = 1f / Pictures;
            // The other side of the same leaf looks the other way.
            float side = leftSide ? -1f : 1f;
            for (int i = 0; i < Parts; i++)
            {
                Vector3 n = Normal(line, i) * side, m = Normal(line, i + 1) * side;
                float u = i / (float)Parts, v = (i + 1f) / Parts;
                if (leftSide)
                {
                    u = 1f - u;
                    v = 1f - v;
                }
                Quad(1, V(line[i], -z), V(line[i + 1], -z), V(line[i + 1], z), V(line[i], z), n, new Vector2(from + u * size, 0f), new Vector2(from + v * size, 0f),
                    new Vector2(from + v * size, 1f), new Vector2(from + u * size, 1f), m);
            }
        }

        private static Vector2 Normal(Vector2[] line, int i)
        {
            var along = line[Mathf.Min(i + 1, Parts)] - line[Mathf.Max(i - 1, 0)];
            return new Vector2(-along.y, along.x).normalized;
        }

        // Wound so that it is seen from where its normal points. The second normal is that of the corners b and c.
        private void Quad(int part, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3? second = null)
        {
            int first = points.Count;
            var other = second ?? normal;
            points.Add(a);
            points.Add(b);
            points.Add(c);
            points.Add(d);
            normals.Add(normal);
            normals.Add(other);
            normals.Add(other);
            normals.Add(normal);
            pictures.Add(ua);
            pictures.Add(ub);
            pictures.Add(uc);
            pictures.Add(ud);
            var list = faces[part];
            bool front = Vector3.Dot(Vector3.Cross(b - a, c - a) + Vector3.Cross(c - a, d - a), normal + other) >= 0f;
            for (int i = 1; i < 3; i++)
            {
                list.Add(first);
                list.Add(first + (front ? i : i + 1));
                list.Add(first + (front ? i + 1 : i));
            }
        }

        // Grey lines that look like print from where one sits. What is really in the book comes from elsewhere.
        private static Texture2D Print()
        {
            var texture = new Texture2D(PageWide * Pictures, PageHigh, TextureFormat.RGBA32, true) { name = "Pages", wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            Color32 blank = new Color32(247, 243, 232, 255), ink = new Color32(112, 106, 100, 255);
            var pixels = new Color32[PageWide * Pictures * PageHigh];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = blank;
            var chance = new System.Random(7);
            const int border = 30, line = 11, letters = 5;
            for (int picture = 0; picture < Pictures; picture++)
            {
                bool begins = true;
                for (int y = PageHigh - border; y > border; y -= line)
                {
                    bool ends = chance.Next(6) == 0;
                    int x = border + (begins ? 14 : 0), last = PageWide - border - (ends ? chance.Next(30, 130) : 0);
                    while (x < last)
                    {
                        int word = Mathf.Min(chance.Next(8, 30), last - x);
                        for (int dy = 0; dy < letters; dy++)
                            for (int dx = 0; dx < word; dx++) pixels[(y - dy) * PageWide * Pictures + picture * PageWide + x + dx] = ink;
                        x += word + 5;
                    }
                    begins = ends;
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }
}
