using UnityEngine;
using UnityEngine.InputSystem;

namespace FourD
{
    /// <summary>Flies the camera through 4D space, throws shapes and draws the on-screen help.</summary>
    [RequireComponent(typeof(Camera))]
    public class Player4D : MonoBehaviour
    {
        public World4D world;
        public Vector4 startPosition = new Vector4(0, 2.6f, -6.5f, 0);
        public float moveSpeed = 5f, anaSpeed = 2f, lookSpeed = 0.12f, turnSpeed = 0.9f, throwSpeed = 11f;

        [Tooltip("Bump into objects instead of passing through them.")]
        public bool solid = true;

        float yaw, pitch;
        int selected;
        bool showHelp = true, straightening;
        GUIStyle text, heading;

        void Start()
        {
            if (world == null) world = FindFirstObjectByType<World4D>();
            GetComponent<Camera>().nearClipPlane = 0.05f;
            ResetView();
        }

        void ResetView()
        {
            straightening = false;
            world.view.ResetOrientation();
            world.view.eye = startPosition;
            yaw = pitch = 0;
        }

        void OnDisable() => Unlock();
        static void Unlock() { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

        void LateUpdate()
        {
            world.PlayerSolid = solid;
            var keys = Keyboard.current;
            var mouse = Mouse.current;
            if (keys != null) HandleKeys(keys);
            if (mouse != null) HandleMouse(mouse);
            ApplyCamera();
            world.Render(transform.position);
        }

        public void ApplyCamera()
        {
            world.view.eye = world.ClampToRoom(world.view.eye, 0.3f);
            transform.SetPositionAndRotation(new Vector3(0, world.view.eye.y, 0), Quaternion.Euler(pitch, yaw, 0));
        }

        static float Axis(Key negative, Key positive) =>
            (Keyboard.current[positive].isPressed ? 1 : 0) - (Keyboard.current[negative].isPressed ? 1 : 0);

        void HandleKeys(Keyboard keys)
        {
            float dt = Time.unscaledDeltaTime;
            float boost = keys.leftShiftKey.isPressed ? 2.5f : 1f;
            Quaternion heading = Quaternion.Euler(0, yaw, 0);

            var move = Vector3.ClampMagnitude(new Vector3(Axis(Key.A, Key.D), 0, Axis(Key.S, Key.W)), 1);
            move = heading * move;
            move.y = Axis(Key.LeftCtrl, Key.Space);
            world.MovePlayer(world.view.Lift(move) * (moveSpeed * boost * dt)
                             + world.view.ana * (Axis(Key.Q, Key.E) * anaSpeed * boost * dt));

            world.view.RotateIntoAna(heading * Vector3.right, Axis(Key.LeftArrow, Key.RightArrow) * turnSpeed * dt);
            world.view.RotateIntoAna(heading * Vector3.forward, Axis(Key.DownArrow, Key.UpArrow) * turnSpeed * dt);

            for (int i = 0; i < Mathf.Min(9, world.ShapeCount); i++) if (keys[Key.Digit1 + i].wasPressedThisFrame) selected = i;
            if (keys.tabKey.wasPressedThisFrame) world.ghosts = (GhostMode)(((int)world.ghosts + 1) % 3);
            if (keys.bKey.wasPressedThisFrame) solid = !solid;
            if (keys.kKey.wasPressedThisFrame) world.ShowColliders = !world.ShowColliders;
            if (keys.gKey.wasPressedThisFrame) world.GravityOn = !world.GravityOn;
            if (keys.pKey.wasPressedThisFrame) world.Paused = !world.Paused;
            if (keys.mKey.wasPressedThisFrame)
                foreach (var model in world.models)
                {
                    model.conversion = (Lift4D)(((int)model.conversion + 1) % 3);
                    model.Rebuild();
                }
            if (keys.nKey.wasPressedThisFrame) world.SoundOn = !world.SoundOn;
            if (keys.cKey.wasPressedThisFrame) straightening = true;
            if (keys.leftArrowKey.isPressed || keys.rightArrowKey.isPressed || keys.upArrowKey.isPressed
                || keys.downArrowKey.isPressed) straightening = false;
            if (straightening) straightening = !world.view.EaseToStart(1 - Mathf.Exp(-7 * dt));
            if (keys.hKey.wasPressedThisFrame) showHelp = !showHelp;
            if (keys.rKey.wasPressedThisFrame) { world.ResetWorld(); ResetView(); }
            if (keys.escapeKey.wasPressedThisFrame) Unlock();
        }

        void HandleMouse(Mouse mouse)
        {
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                if (mouse.leftButton.wasPressedThisFrame) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
                return;
            }
            Vector2 delta = mouse.delta.ReadValue() * lookSpeed;
            if (mouse.rightButton.isPressed)
            {
                straightening = false;
                Quaternion heading = Quaternion.Euler(0, yaw, 0);
                world.view.RotateIntoAna(heading * Vector3.right, delta.x * Mathf.Deg2Rad);
                world.view.RotateIntoAna(heading * Vector3.forward, delta.y * Mathf.Deg2Rad);
            }
            else
            {
                yaw += delta.x;
                pitch = Mathf.Clamp(pitch - delta.y, -89, 89);
            }
            if (mouse.leftButton.wasPressedThisFrame)
            {
                Vector4 aim = world.view.Lift(Quaternion.Euler(pitch, yaw, 0) * Vector3.forward);
                var thrown = world.Spawn(selected, world.ClampToRoom(world.view.eye + aim * 1.3f, 0.5f), aim * throwSpeed);
                world.Audio.PlayThrow(thrown);
            }
        }

        void OnGUI()
        {
            if (world == null || world.Physics == null) return;
            if (text == null)
            {
                text = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, normal = { textColor = Color.white } };
                heading = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter };
            }
            float scale = Mathf.Max(0.6f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float width = Screen.width / scale, height = Screen.height / scale;

            Box(new Rect(width / 2 - 2, height / 2 - 2, 4, 4), Color.white);
            DrawAnaGauge(new Rect(width - 70, height / 2 - 190, 14, 380));

            string help = showHelp
                ? "<b>4D SPACE</b>\nClick to capture the mouse, Esc to release it\n\n" +
                  "WASD, Space, Ctrl   move (Shift: faster)\n" +
                  "<color=#ff9540>E</color> / <color=#5fa8ff>Q</color>   move along the 4th axis (ana / kata)\n" +
                  "Arrows, or right-drag   turn into the 4th axis\nC   undo that turning\n\n" +
                  "1-5   pick a shape, 6-9 a converted model\nLeft click   throw it\n" +
                  "M   change how models become 4D\nTab   ghost outlines\nK   show colliders\nB   bump into objects\nG   gravity\nN   sound\nP   pause\nR   restart\nH   hide this\n\n"
                : "H   help\n\n";
            help += $"Shape: {world.ShapeName(selected)}\nGhosts: {world.ghosts}\n" +
                    $"Bump into objects: {(solid ? "on" : "off")}{(world.ShowColliders ? "   Colliders shown" : "")}\n" +
                    $"Gravity: {(world.GravityOn ? "on" : "off")}   Sound: {(world.SoundOn ? "on" : "off")}{(world.Paused ? "   PAUSED" : "")}\n" +
                    $"Position: {world.view.eye.x:0.0}, {world.view.eye.y:0.0}, {world.view.eye.z:0.0}, w {world.view.eye.w:0.0}\n" +
                    $"Hidden axis is {Mathf.Acos(Mathf.Clamp01(Mathf.Abs(world.view.ana.w))) * Mathf.Rad2Deg:0}° from W";
            var area = new Rect(16, 16, 350, text.CalcHeight(new GUIContent(help), 330) + 16);
            Box(area, new Color(0, 0, 0, 0.6f));
            GUI.Label(new Rect(area.x + 10, area.y + 8, 330, area.height), help, text);
        }

        // Shows where every body is along the axis you cannot see, relative to you.
        void DrawAnaGauge(Rect bar)
        {
            const float Range = 6f;
            Box(new Rect(bar.x - 32, bar.y - 30, bar.width + 64, bar.height + 60), new Color(0, 0, 0, 0.6f));
            Box(bar, new Color(1, 1, 1, 0.15f));
            GUI.Label(new Rect(bar.x - 40, bar.y - 28, bar.width + 80, 24), "<color=#ff9540>ana E</color>", heading);
            GUI.Label(new Rect(bar.x - 40, bar.yMax + 4, bar.width + 80, 24), "<color=#5fa8ff>kata Q</color>", heading);
            foreach (var body in world.Physics.bodies)
            {
                if (body.hidden) continue;
                float d = world.view.Depth(body.position);
                bool visible = Mathf.Abs(d) < body.shape.outerRadius;
                float y = bar.center.y - Mathf.Clamp(d / Range, -1, 1) * bar.height / 2;
                Color c = body.color;
                c.a = visible ? 1 : 0.55f;
                Box(new Rect(bar.x - (visible ? 6 : 0), y - 2, bar.width + (visible ? 12 : 0), 4), c);
            }
            Box(new Rect(bar.x - 14, bar.center.y - 1, bar.width + 28, 2), Color.white);
        }

        static void Box(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
