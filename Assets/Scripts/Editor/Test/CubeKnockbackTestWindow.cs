using Commar.CubicLand.Cube;
using UnityEditor;
using UnityEngine;

namespace Commar.CubicLand.Editor
{
    public sealed class CubeKnockbackTestWindow : EditorWindow
    {
        private enum TargetType
        {
            Golem,
            Obstacle
        }

        private const string MENU_NAME = "Cube Knockback Test";

        [SerializeField] private TargetType _targetType;
        [SerializeField] private GolemCore _golem;
        [SerializeField] private ObstacleCube _obstacle;
        [SerializeField] private float _distanceFactor = 0.5f;

        [MenuItem(CubicLandEditorUtils.MAIN_PATH + MENU_NAME)]
        private static void Open()
        {
            GetWindow<CubeKnockbackTestWindow>(MENU_NAME);
        }

        private void OnGUI()
        {
            _targetType = (TargetType)EditorGUILayout.EnumPopup("Target Type", _targetType);

            Component target;
            if (_targetType == TargetType.Golem)
            {
                _golem = (GolemCore)EditorGUILayout.ObjectField("Target", _golem, typeof(GolemCore), true);
                target = _golem;
            }
            else
            {
                _obstacle = (ObstacleCube)EditorGUILayout.ObjectField("Target", _obstacle, typeof(ObstacleCube), true);
                target = _obstacle;
            }

            _distanceFactor = EditorGUILayout.Slider("Distance Factor", _distanceFactor, 0f, 1f);

            float distance = Mathf.Lerp(CubeConfig.MinKnockbackDistance, CubeConfig.CUBE_BASE_LENGTH * 10f, _distanceFactor);

            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode to apply knockback.", MessageType.Info);
                return;
            }

            if (target == null || !target.gameObject.scene.IsValid() || !target.gameObject.activeInHierarchy ||
                !target.TryGetComponent(out Rigidbody rigidbody) || rigidbody.isKinematic)
            {
                EditorGUILayout.HelpBox("Select an active GolemCore or ObstacleCube with a dynamic Rigidbody.",
                    MessageType.Info);
                return;
            }

            ICubeMotionAdjuster motionAdjuster;
            float mass;
            string distanceLabel;

            if (target is ObstacleCube obstacle && obstacle.isActiveAndEnabled &&
                obstacle.Cube != null && obstacle.Cube.CubeData != null)
            {
                motionAdjuster = _obstacle;
                mass = _obstacle.Cube.Mass;
                distanceLabel = "Distance Setting";
            }
            else if (target is GolemCore golem && golem.isActiveAndEnabled &&
                golem.MotionController is ICubeMotionAdjuster golemMotion)
            {
                motionAdjuster = golemMotion;
                mass = rigidbody.mass;
                distanceLabel = "Target Distance (Before Grid Snap)";
            }
            else
            {
                EditorGUILayout.HelpBox("The selected object has no initialized knockback target.", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField(distanceLabel, distance.ToString("0.###"));
            float magnitude = CubeUtil.CalculateKnockbackImpulse(mass, distance);
            float yMagnitude = CubeUtil.CalculateLiftForce(rigidbody, distance);
            EditorGUILayout.LabelField("Requested Impulse Magnitude", magnitude.ToString("0.###"));
            EditorGUILayout.LabelField("Knockback Direction");

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawDirectionButton("↖", "−X, +Z", new Vector3(-1f, 0f, 1f), magnitude, motionAdjuster);
                DrawDirectionButton("↑", "+Z", Vector3.forward, magnitude, motionAdjuster);
                DrawDirectionButton("↗", "+X, +Z", new Vector3(1f, 0f, 1f), magnitude, motionAdjuster);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawDirectionButton("←", "−X", Vector3.left, magnitude, motionAdjuster);
                DrawDirectionButton("Y+", "Upward (+Y)", Vector3.up, yMagnitude, motionAdjuster);
                DrawDirectionButton("→", "+X", Vector3.right, magnitude, motionAdjuster);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawDirectionButton("↙", "−X, −Z", new Vector3(-1f, 0f, -1f), magnitude, motionAdjuster);
                DrawDirectionButton("↓", "−Z", Vector3.back, magnitude, motionAdjuster);
                DrawDirectionButton("↘", "+X, −Z", new Vector3(1f, 0f, -1f), magnitude, motionAdjuster);
            }
        }

        private static void DrawDirectionButton(string label, string tooltip, Vector3 direction,
            float magnitude, ICubeMotionAdjuster motionAdjuster)
        {
            const float DirectionButtonSize = 44f;

            if (GUILayout.Button(new GUIContent(label, tooltip),
                GUILayout.Width(DirectionButtonSize), GUILayout.Height(DirectionButtonSize)))
            {
                motionAdjuster.ApplyKnockback(direction.normalized * magnitude);
            }
        }
    }
}