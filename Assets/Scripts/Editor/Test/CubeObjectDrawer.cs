using Commar.CubicLand.Cube;
using UnityEditor;
using UnityEngine;

namespace Commar.CubicLand.Editor
{
    [CustomEditor(typeof(CubeObject))]
    public class CubeObjectDrawer : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();

            CubeObject cube = (CubeObject)target;
            if (!Application.isPlaying || cube.CubeData == null)
            {
                EditorGUILayout.HelpBox("플레이 중 큐브가 초기화되면 스탯이 표시됩니다.", MessageType.Info);
                return;
            }

            StatusValue status = cube.CubeData.StatusValue;
            float ratio = status.MaxHP > 0 ? (float)status.HP / status.MaxHP : 0f;
            EditorGUILayout.LabelField("현재 스탯", EditorStyles.boldLabel);
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), Mathf.Clamp01(ratio),
                $"HP {status.HP} / {status.MaxHP} ({ratio * 100f:0.#}%)");
            EditorGUILayout.LabelField("방어력", status.Armor.ToString());
            EditorGUILayout.LabelField("공격력", status.Attack.ToString());
            EditorGUILayout.LabelField("파츠 질량 (피해 계산)", cube.Mass.ToString());

            StatusPoint points = cube.CubeData.StatusPoint;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("강화 포인트", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("HP", points.HP.ToString());
            EditorGUILayout.LabelField("방어", points.Armor.ToString());
            EditorGUILayout.LabelField("공격", points.Attack.ToString());
        }
    }
}