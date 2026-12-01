using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace EmpathyBytes.Buzz
{
    /// <summary>
    /// The in-tour Buzz experience: a floating "Ask Buzz" button near the visitor's chest (poke it, press the
    /// left controller's Y button, or press B in the Editor). Buzz is built on first use, walks up, waves and
    /// greets; then a floating question panel appears. Poke a question to ask; "Say goodbye" sends him away.
    /// </summary>
    public class BuzzTourController : MonoBehaviour
    {
        private static readonly string[] Questions =
        {
            "What is this room about?",
            "Tell me something about Georgia Tech.",
            "Tell me a fun fact!",
            "What can I do on this tour?"
        };

        private GameObject guideGO;
        private BuzzGuide guide;
        private BuzzSummon summon;
        private BuzzPokeButton summonButton;
        private Transform panel, menuRoot, kbRoot;
        private bool building, active;
        private Vector3 summonPos, panelPos;
        private bool placed;
        private BuzzMotion motion;
        private bool panelLocked;
        private float stillSince = -1f;
        private RectTransform signRect;
        private float nextSignSearch;
        private Vector3 signButtonPos;
        private bool haveSign;
        private int signTries;
        private bool isMainMenu;
        private bool wasB;
        private float zoom = 0.5f;
        private Vector3 layoutHead, layoutF, layoutR;

        private void Start()
        {
#if UNITY_EDITOR
            Application.runInBackground = true;   // keep the game ticking when the Editor window is not focused
#endif
            BuzzTouchers.SetTourBlocked(false);
            isMainMenu = SceneManager.GetActiveScene().name == "Main Menu";
            // "Ask Buzz" button
            summonButton = BuzzPokeButton.Create(null, "Ask Buzz\n(click B)", new Vector2(0.18f, 0.10f), Vector3.zero,
                new Color(0.93f, 0.78f, 0.25f), new Color(0.07f, 0.07f, 0.09f));
            summonButton.OnPressed.AddListener(Summon);

            // Question panel (hidden until Buzz is here): a menu and an on-screen keyboard share the same spot.
            panel = new GameObject("BuzzQuestionPanel").transform;
            menuRoot = new GameObject("Menu").transform; menuRoot.SetParent(panel, false);
            kbRoot = new GameObject("Keyboard").transform; kbRoot.SetParent(panel, false);
            Color gold = new Color(0.93f, 0.78f, 0.25f), ink = new Color(0.07f, 0.07f, 0.09f);
            float step = 0.1f, y = step * 3f;
            foreach (var q in Questions)
            {
                string question = q;
                var b = BuzzPokeButton.Create(menuRoot, question, new Vector2(0.52f, 0.085f), new Vector3(0f, y, 0f), gold, ink);
                b.OnPressed.AddListener(() => { if (guide != null) guide.Ask(question); });
                y -= step;
            }
            var type = BuzzPokeButton.Create(menuRoot, "Type your own question", new Vector2(0.52f, 0.085f), new Vector3(0f, y, 0f), new Color(0.6f, 0.85f, 0.95f), ink);
            type.OnPressed.AddListener(() => ShowKeyboard(true));
            y -= step;
            var repeat = BuzzPokeButton.Create(menuRoot, "Repeat", new Vector2(0.52f, 0.085f), new Vector3(0f, y, 0f), new Color(0.85f, 0.85f, 0.85f), ink);
            repeat.OnPressed.AddListener(() => { if (guide != null) guide.RepeatLast(); });
            y -= step;
            var bye = BuzzPokeButton.Create(menuRoot, "Say goodbye", new Vector2(0.52f, 0.085f), new Vector3(0f, y, 0f), new Color(0.55f, 0.55f, 0.58f), Color.white);
            bye.OnPressed.AddListener(Dismiss);
            BuzzPokeButton.Create(menuRoot, "B: open / close Buzz\nLeft stick: make Buzz bigger / smaller\nControllers: aim + squeeze trigger\nHands: poke with a finger", new Vector2(0.52f, 0.15f), new Vector3(0f, y - 0.19f, 0f),
                new Color(0.16f, 0.17f, 0.2f), Color.white);

            BuildKeyboard(gold, ink);
            kbRoot.gameObject.SetActive(false);
            panel.gameObject.SetActive(false);
        }

        // ---- On-screen keyboard (works with hands and controller lasers) ----
        private BuzzPokeButton typedBox;
        private readonly System.Text.StringBuilder typed = new System.Text.StringBuilder();

        private void BuildKeyboard(Color gold, Color ink)
        {
            Color key = new Color(0.93f, 0.93f, 0.95f);
            typedBox = BuzzPokeButton.Create(kbRoot, "_", new Vector2(0.56f, 0.07f), new Vector3(0f, 0.17f, 0f), new Color(0.16f, 0.17f, 0.2f), Color.white);
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            float ky = 0.09f;
            foreach (var row in rows)
            {
                float x0 = -(row.Length - 1) * 0.056f * 0.5f;
                for (int i = 0; i < row.Length; i++)
                {
                    char c = char.ToLower(row[i]);
                    var kb = BuzzPokeButton.Create(kbRoot, row[i].ToString(), new Vector2(0.052f, 0.05f), new Vector3(x0 + i * 0.056f, ky, 0f), key, ink);
                    kb.LaserOnly = true;
                    kb.OnPressed.AddListener(() => TypeChar(c));
                }
                if (row == rows[2])
                {
                    var del = BuzzPokeButton.Create(kbRoot, "DEL", new Vector2(0.09f, 0.05f), new Vector3(x0 + row.Length * 0.056f + 0.02f, ky, 0f), new Color(0.95f, 0.6f, 0.55f), ink);
                    del.LaserOnly = true;
                    del.OnPressed.AddListener(() => { if (typed.Length > 0) typed.Length--; RefreshTyped(); });
                }
                ky -= 0.056f;
            }
            var back = BuzzPokeButton.Create(kbRoot, "Back", new Vector2(0.14f, 0.05f), new Vector3(-0.205f, ky, 0f), new Color(0.55f, 0.55f, 0.58f), Color.white);
            back.LaserOnly = true;
            back.OnPressed.AddListener(() => ShowKeyboard(false));
            var q = BuzzPokeButton.Create(kbRoot, "?", new Vector2(0.052f, 0.05f), new Vector3(-0.103f, ky, 0f), key, ink);
            q.LaserOnly = true;
            q.OnPressed.AddListener(() => TypeChar('?'));
            var space = BuzzPokeButton.Create(kbRoot, "space", new Vector2(0.20f, 0.05f), new Vector3(0.029f, ky, 0f), key, ink);
            space.LaserOnly = true;
            space.OnPressed.AddListener(() => TypeChar(' '));
            var send = BuzzPokeButton.Create(kbRoot, "Send", new Vector2(0.14f, 0.05f), new Vector3(0.205f, ky, 0f), gold, ink);
            send.LaserOnly = true;
            send.OnPressed.AddListener(SendTyped);
        }

        private void TypeChar(char c)
        {
            if (typed.Length >= 70) return;
            typed.Append(c);
            RefreshTyped();
        }

        private void RefreshTyped() { typedBox.SetLabel(typed.Length == 0 ? "type your question..." : typed.ToString() + "_"); }

        private void ShowKeyboard(bool on)
        {
            kbRoot.localScale = Vector3.one * 1.3f;
            kbRoot.gameObject.SetActive(on);
            menuRoot.gameObject.SetActive(!on);
            if (on) { typed.Length = 0; RefreshTyped(); }
        }

        private void SendTyped()
        {
            string q = typed.ToString().Trim();
            if (q.Length == 0) return;
            if (guide != null) guide.Ask(q);
            ShowKeyboard(false);
        }

        // Buzz and his menu stay where they appeared. Zoom only makes both bigger or smaller, and the menu stays beside him.
        private Vector3 buzzPos;
        private bool onMap;
        private float buzzSurface;
        private const float BuzzRel = 0.45f;   // Buzz is drawn smaller than the menu so they are in proportion

        // Buzz stands on top of the campus map when it is there (so the map never hides his legs), otherwise on the floor.
        private float SurfaceY(Vector3 p)
        {
            var rig = GameObject.Find("OVRCameraRig Variant") ?? GameObject.Find("OVRCameraRig");
            float floor = rig != null ? rig.transform.position.y : 0f;
            onMap = false;
            foreach (var go in FindObjectsOfType<Transform>())
            {
                if (go == null || !go.name.ToLowerInvariant().Contains("gatechcampus")) continue;
                bool any = false; Bounds b = new Bounds();
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
                if (any && Mathf.Abs(p.x - b.center.x) < b.extents.x + 0.3f && Mathf.Abs(p.z - b.center.z) < b.extents.z + 0.3f && b.max.y < floor + 1.6f)
                { onMap = true; return Mathf.Max(floor, b.max.y); }
            }
            return floor;
        }
        private void ApplyLayout()
        {
            Vector3 pp = buzzPos + layoutR * (0.5f * zoom); pp.y = (onMap ? buzzSurface + 0.04f : layoutHead.y - 0.45f) + 0.565f * zoom;   // the menu stands on the same surface as Buzz and never dips into the map
            Face(panel, pp, layoutHead);
            panel.localScale = Vector3.one * zoom;
            if (guide != null) guide.BubbleScale = zoom * 0.4f;
            Set(motion, "baseHeight", zoom * BuzzRel);   // keeps his feet on the surface when he is scaled
            if (motion != null && motion.Body != null) motion.Body.localScale = Vector3.one * zoom * BuzzRel;
        }

        private void Update()
        {
            var cam = Camera.main;
            if (cam == null) return;

#if UNITY_EDITOR
            if (Input.GetKeyDown(KeyCode.B) || Input.GetKeyDown(KeyCode.Space)) { Debug.Log("Buzz: key pressed, toggling summon"); if (active) Dismiss(); else Summon(); }
#endif
            bool bb = BuzzTouchers.ButtonHeld(XRNode.RightHand, CommonUsages.secondaryButton);   // right controller B
            if (bb && !wasB) { if (active) Dismiss(); else Summon(); }
            wasB = bb;

            // Left thumbstick: move Buzz and his menu farther away / closer.
            if (active)
            {
                var ld = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                if (ld.isValid && ld.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick) && Mathf.Abs(stick.y) > 0.2f)
                {
                    zoom = Mathf.Clamp(zoom + stick.y * 0.6f * Time.deltaTime, 0.35f, 1.6f);
                    ApplyLayout();
                }
            }

            Vector3 head = cam.transform.position;
            LogTouchPoints();

            // "Ask Buzz" button: locked to the top right of the visitor's view, always in the same place in every room.
            Vector3 target = head + cam.transform.forward * 0.7f + cam.transform.right * 0.17f + cam.transform.up * 0.06f;
            float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
            if (!placed) { summonPos = target; placed = true; }
            summonPos = Vector3.Lerp(summonPos, target, k);
            var bt = summonButton.transform;
            bt.position = summonPos;
            Vector3 away = summonPos - head;
            if (away.sqrMagnitude > 0.0001f) bt.rotation = Quaternion.LookRotation(away, cam.transform.up);   // +Z away from the visitor
        }

        private int lastTipCount = -1;
        private void LogTouchPoints()
        {
            var tips = BuzzTouchers.Tips();
            if (tips.Count == lastTipCount) return;
            lastTipCount = tips.Count;
            var names = new System.Text.StringBuilder();
            foreach (var t in tips) if (t != null) names.Append(t.name).Append(", ");
            Debug.Log("Buzz: " + tips.Count + " touch point(s): " + names);
        }

        private void FindSign(Vector3 head)
        {
            foreach (var t in FindObjectsOfType<TMPro.TMP_Text>())
            {
                if (t == null || t.text == null || t.text.IndexOf("Welcome", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var rt = t.rectTransform;
                var canvas = t.canvas != null ? t.canvas.rootCanvas : null;
                if (canvas != null && canvas.renderMode == RenderMode.WorldSpace)
                {
                    var crt = canvas.GetComponent<RectTransform>();
                    var cc = new Vector3[4]; crt.GetWorldCorners(cc);
                    if (Vector3.Distance(cc[0], cc[3]) < 4f) rt = crt;
                }
                var c = new Vector3[4]; rt.GetWorldCorners(c);
                Vector3 center = (c[0] + c[2]) * 0.5f;
                Vector3 right = (c[3] - c[0]); right.y = 0f; right = right.normalized;
                float halfW = Vector3.Distance(c[0], c[3]) * 0.5f;
                // Put the button on the visitor's RIGHT of the sign (the title is on the left), clear of the sign's edge.
                Vector3 toHead = head - center; toHead.y = 0f;
                if (Vector3.Dot(rt.forward, toHead) > 0f) right = -right;   // the visitor is looking at the sign's back side
                Vector3 pos = center + right * (halfW + 0.32f);
                float floorY = GameObject.Find("OVRCameraRig") != null ? GameObject.Find("OVRCameraRig").transform.position.y : 0f;
                pos.y = Mathf.Clamp(center.y, floorY + 0.9f, floorY + 1.7f);
                signButtonPos = pos;
                haveSign = true;
                Debug.Log("Buzz: placed the Ask Buzz button next to the Welcome sign at " + pos);
                return;
            }
        }

        private static void Face(Transform t, Vector3 pos, Vector3 head)
        {
            t.position = pos;
            Vector3 d = pos - head; d.y = 0f;
            if (d.sqrMagnitude > 0.0001f) t.rotation = Quaternion.LookRotation(d);   // +Z away from the visitor, face toward them
        }

        public void Summon()
        {
            Debug.Log("Buzz: summon requested (active=" + active + ", building=" + building + ")");
            if (active || building) return;
            StartCoroutine(SummonRoutine());
        }

        private IEnumerator SummonRoutine()
        {
            building = true;
            if (guideGO == null) BuildGuide();
            if (summon == null) { Debug.LogWarning("Buzz: could not build the guide"); building = false; yield break; }
            yield return null;   // let the new components start
            yield return null;
            summon.Summon();
            Debug.Log("Buzz: summoned");
            active = true;
            BuzzTouchers.SetTourBlocked(true);

            // Menu and Buzz appear together, side by side, within arm's reach: the menu on the visitor's right, Buzz just left of it.
            var cam = Camera.main;
            if (cam != null)
            {
                layoutHead = cam.transform.position;
                layoutF = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
                if (layoutF.sqrMagnitude < 0.001f) layoutF = Vector3.forward;
                layoutR = Vector3.Cross(Vector3.up, layoutF);
                buzzPos = layoutHead + layoutF * 0.95f - layoutR * 0.3f;
                buzzSurface = SurfaceY(buzzPos);
                motion.FloorY = buzzSurface;
                zoom = 0.5f;
                ShowKeyboard(false);
                motion.SnapTo(buzzPos);
                ApplyLayout();
            }
            building = false;
            summonButton.gameObject.SetActive(false);
            panel.gameObject.SetActive(true);
        }

        public void Dismiss()
        {
            if (summon != null) summon.Dismiss();
            active = false;
            BuzzTouchers.SetTourBlocked(false);
            if (motion != null && motion.Body != null) motion.Body.localScale = Vector3.one;
            summonButton.gameObject.SetActive(true);
            panel.gameObject.SetActive(false);
        }

        private void BuildGuide()
        {
            guideGO = new GameObject("BuzzTourGuide");
            guideGO.SetActive(false);                                   // set up fields before any Awake runs
            guide = guideGO.AddComponent<BuzzGuide>();
            motion = guideGO.AddComponent<BuzzMotion>();
            var bee = guideGO.AddComponent<BuzzBee>();
            summon = guideGO.AddComponent<BuzzSummon>();

            Set(guide, "knowledgeBase", Resources.Load<TextAsset>("Buzz/BuzzKnowledge"));
            Set(guide, "askOnStart", false);
            Set(bee, "mascotObj", Resources.Load<TextAsset>("Buzz/Buzz_Mascot_obj"));
            Set(bee, "characterScale", 0.6f);
            Set(bee, "characterFootOffset", 1f);
            Set(motion, "noticeRange", 12f);
            Set(motion, "stopDistance", 1.6f);   // larger than where he is placed, so he stays beside the menu instead of walking up in front of it

            guide.SetContext("The visitor is in the \"" + SceneManager.GetActiveScene().name + "\" area of the Georgia Tech Immersive VR Tour.");
            guideGO.SetActive(true);                                    // Awake: BuzzBee builds the "Buzz#1" body

            // Hide the freshly built body right away (it spawns at the origin) and hand it to BuzzMotion directly,
            // because GameObject.Find cannot find inactive objects.
            var body = GameObject.Find("Buzz#1");
            if (body != null) { Set(motion, "body", body.transform); body.SetActive(false); }
        }

        private static void Set(object target, string field, object value)
        {
            var f = target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (f != null) f.SetValue(target, value);
            else Debug.LogWarning("Buzz: could not set field " + field + " on " + target.GetType().Name);
        }
    }
}
