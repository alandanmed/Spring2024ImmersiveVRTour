using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace EmpathyBytes.Buzz
{
    /// <summary>
    /// Finds the points a visitor can poke buttons with. First choice: the very same fingertip / controller objects the
    /// tour's own buttons use (read from the scene's ExitButton / FingerDistanceEventHandler), so Buzz's buttons work
    /// exactly like the tour's. Backup: any tracked index fingertip or controller tip inside "OVRCameraRig".
    /// </summary>
    public static class BuzzTouchers
    {
        private static readonly List<Transform> tips = new List<Transform>();
        private static readonly List<Transform> sceneTips = new List<Transform>();
        private static int sceneTipsHandle = -1;
        private static float nextScan;
        private static Transform leftTip, rightTip;
        private static readonly string[] Fields = { "leftIndex", "rightIndex", "leftControllerIndex", "rightControllerIndex" };

        /// <summary>The camera rig root. In the tour scenes it is called "OVRCameraRig Variant", so find it from the main camera.</summary>
        private static Transform FindRig()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                for (Transform t = cam.transform; t != null; t = t.parent)
                    if (t.name.Contains("OVRCameraRig")) return t;
                if (cam.transform.parent != null && cam.transform.parent.parent != null) return cam.transform.parent.parent;
            }
            var go = GameObject.Find("OVRCameraRig Variant");
            if (go == null) go = GameObject.Find("OVRCameraRig");
            return go != null ? go.transform : null;
        }

        public static List<Transform> Tips()
        {
            if (Time.unscaledTime >= nextScan) { Scan(); nextScan = Time.unscaledTime + 0.75f; }
            return tips;
        }

        private static void Scan()
        {
            tips.Clear();

            // The tour's own touch points (found once per scene, retried while none are found).
            int handle = SceneManager.GetActiveScene().handle;
            if (handle != sceneTipsHandle || sceneTips.Count == 0)
            {
                sceneTipsHandle = handle;
                sceneTips.Clear();
                foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    string tn = mb.GetType().Name;
                    if (tn != "ExitButton" && tn != "FingerDistanceEventHandler") continue;
                    foreach (var fn in Fields)
                    {
                        var f = mb.GetType().GetField(fn, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                        var go = f != null ? f.GetValue(mb) as GameObject : null;
                        if (go != null && !sceneTips.Contains(go.transform)) sceneTips.Add(go.transform);
                    }
                }
            }
            foreach (var t in sceneTips) if (t != null && t.gameObject.activeInHierarchy) tips.Add(t);

            var rig = FindRig();
            if (rig == null) return;

            foreach (var t in rig.GetComponentsInChildren<Transform>(false))
            {
                string n = t.name;
                if ((n.Contains("IndexTip") || n.Contains("Index_Tip")) && !tips.Contains(t)) tips.Add(t);
            }

            // Controllers count only while they are actually tracked (an idle controller sits at the origin).
            AddControllerTip(rig, "LeftControllerAnchor", XRNode.LeftHand, ref leftTip);
            AddControllerTip(rig, "RightControllerAnchor", XRNode.RightHand, ref rightTip);
        }

        private static void AddControllerTip(Transform rig, string anchorName, XRNode node, ref Transform tip)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid || !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked) return;
            if (tip == null)
            {
                Transform anchor = null;
                foreach (var t in rig.GetComponentsInChildren<Transform>(true)) if (t.name == anchorName) { anchor = t; break; }
                if (anchor == null) return;
                var g = new GameObject("BuzzControllerTip");
                g.transform.SetParent(anchor, false);
                g.transform.localPosition = new Vector3(0f, 0f, 0.07f);   // a little in front of the grip
                tip = g.transform;
            }
            tips.Add(tip);
        }

        // ---- Controller laser pointers (point at a Buzz button and squeeze the trigger) ----
        public struct Pointer { public Ray ray; public bool triggerDown, triggerHeld; public XRNode node; }
        private static LineRenderer leftLaser, rightLaser;
        private static bool leftPrev, rightPrev;
        private static int pointerFrame = -1;
        private static readonly List<Pointer> pointers = new List<Pointer>();

        public static List<Pointer> Pointers()
        {
            if (pointerFrame == Time.frameCount) return pointers;
            pointerFrame = Time.frameCount;
            pointers.Clear();
            stopLast.Clear(); foreach (var kv in stopNow) stopLast[kv.Key] = kv.Value;
            stopNow.Clear();
            var rig = FindRig();
            if (rig == null) return pointers;
            Poll(rig, "LeftControllerAnchor", XRNode.LeftHand, ref leftLaser, ref leftPrev);
            Poll(rig, "RightControllerAnchor", XRNode.RightHand, ref rightLaser, ref rightPrev);
            Assist();
            return pointers;
        }


        // ---- Laser support for the tour's own touch buttons (map markers, exit spheres) ----
        private class TourTarget { public MonoBehaviour mb; public Transform t; public GameObject left, right; }
        private static readonly List<TourTarget> targets = new List<TourTarget>();
        private static int targetsScene = -1;
        private class Held { public Transform tip, parent; public Vector3 lp; public Quaternion lr; public bool used; }
        private static readonly Dictionary<Transform, Held> held = new Dictionary<Transform, Held>();

        /// <summary>While Buzz is out, the tour's own touch buttons (map markers, exits) are switched off so a press only reaches Buzz.</summary>
        public static bool Blocked { get; private set; }
        public static void SetTourBlocked(bool blocked)
        {
            Blocked = blocked;
            FindTargets();
            foreach (var tg in targets) if (tg.mb != null) tg.mb.enabled = !blocked;
        }

        private static void FindTargets()
        {
            int h = SceneManager.GetActiveScene().handle;
            if (h == targetsScene && targets.Count > 0) return;
            if (h != targetsScene) { held.Clear(); }
            targetsScene = h;
            targets.Clear();
            foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (mb == null) continue;
                string tn = mb.GetType().Name;
                if (tn != "ExitButton" && tn != "FingerDistanceEventHandler") continue;
                GameObject Get(string fn)
                {
                    var f = mb.GetType().GetField(fn, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                    return f != null ? f.GetValue(mb) as GameObject : null;
                }
                targets.Add(new TourTarget { mb = mb, t = mb.transform, left = Get("leftControllerIndex"), right = Get("rightControllerIndex") });
            }
        }

        private static void Assist()
        {
            FindTargets();
            foreach (var kv in held) kv.Value.used = false;
            foreach (var pt in pointers)
            {
                if (Blocked) break;
                TourTarget best = null; float bestPerp = 0.14f; Vector3 dir = pt.ray.direction;
                foreach (var tg in targets)
                {
                    if (tg.t == null || !tg.t.gameObject.activeInHierarchy) continue;
                    Vector3 v = tg.t.position - pt.ray.origin;
                    float along = Vector3.Dot(v, dir);
                    if (along < 0.1f || along > 8f) continue;
                    float perp = (v - dir * along).magnitude;
                    if (perp < bestPerp) { bestPerp = perp; best = tg; }
                }
                if (best == null) continue;
                ReportHit(pt.node, Vector3.Dot(best.t.position - pt.ray.origin, dir));
                var tipObj = pt.node == XRNode.LeftHand ? best.left : best.right;
                if (tipObj == null) continue;
                var tip = tipObj.transform;
                if (!held.TryGetValue(tip, out var hd))
                {
                    hd = new Held { tip = tip, parent = tip.parent, lp = tip.localPosition, lr = tip.localRotation };
                    held[tip] = hd;
                    tip.SetParent(null, true);
                }
                hd.used = true;
                tip.position = pt.triggerHeld ? best.t.position : best.t.position - dir * 0.05f;   // hover, or press while the trigger is squeezed
            }
            foreach (var kv in held)
            {
                var hd = kv.Value;
                if (hd.used || hd.tip == null) continue;
                hd.tip.SetParent(hd.parent, false);
                hd.tip.localPosition = hd.lp; hd.tip.localRotation = hd.lr;
            }
            var done = new List<Transform>();
            foreach (var kv in held) if (!kv.Value.used) done.Add(kv.Key);
            foreach (var k in done) held.Remove(k);
        }

        private static float nextPointerLog;

        private static void Poll(Transform rig, string anchorName, XRNode node, ref LineRenderer laser, ref bool prev)
        {
            if (laser != null) laser.enabled = false;
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid) { prev = false; return; }

            // Pose straight from the XR device (no dependence on anchor names or the isTracked flag).
            Transform space = rig.Find("TrackingSpace");
            if (space == null) space = rig;
            Vector3 pos; Quaternion rot;
            if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 lp) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion lr) || lp == Vector3.zero)
            {
                prev = false; return;
            }
            pos = space.TransformPoint(lp);
            rot = space.rotation * lr;

            if (laser == null)
            {
                var g = new GameObject("BuzzLaser");
                laser = g.AddComponent<LineRenderer>();
                laser.useWorldSpace = true;
                laser.positionCount = 2;
                laser.startWidth = 0.006f; laser.endWidth = 0.003f;
                var sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                var m = new Material(sh);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(1f, 0.85f, 0.2f));
                if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(1f, 0.85f, 0.2f));
                laser.sharedMaterial = m;
            }
            bool trig = (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool tb) && tb) ||
                        (device.TryGetFeatureValue(CommonUsages.trigger, out float tv) && tv > 0.6f) ||
                        (device.TryGetFeatureValue(CommonUsages.gripButton, out bool gb) && gb);
            var ray = new Ray(pos, rot * Quaternion.Euler(PointerTilt, 0f, 0f) * Vector3.forward);
            pointers.Add(new Pointer { ray = ray, triggerDown = trig && !prev, triggerHeld = trig, node = node });
            prev = trig;
            laser.SetPosition(0, ray.origin);
            float len = LaserLength;
            if (stopLast.TryGetValue(node, out float sd) && sd > 0.05f) len = Mathf.Min(len, sd);
            laser.SetPosition(1, ray.origin + ray.direction * len);
            laser.enabled = LaserVisible;
            if (Time.unscaledTime > nextPointerLog)
            {
                nextPointerLog = Time.unscaledTime + 3f;
                Debug.Log("Buzz: pointer " + node + " pos=" + pos.ToString("F2") + " dir=" + ray.direction.ToString("F2"));
            }
        }

        private static readonly Dictionary<XRNode, float> stopNow = new Dictionary<XRNode, float>();
        private static readonly Dictionary<XRNode, float> stopLast = new Dictionary<XRNode, float>();
        /// <summary>Buttons report how far along a controller's ray they were hit, so the laser ends there instead of passing through.</summary>
        public static void ReportHit(XRNode node, float distance)
        {
            if (!stopNow.TryGetValue(node, out float d) || distance < d) stopNow[node] = distance;
        }

        public static float PointerTilt = 55f;   // pitch the ray down from the controller's grip axis, like the Quest system menu pointer
        public static float LaserLength = 4f;
        public static bool LaserVisible = true;

        /// <summary>True while the given controller button (e.g. the left Y button) is held.</summary>
        public static bool ButtonHeld(XRNode node, InputFeatureUsage<bool> usage)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            return device.isValid && device.TryGetFeatureValue(usage, out bool v) && v;
        }
    }
}
