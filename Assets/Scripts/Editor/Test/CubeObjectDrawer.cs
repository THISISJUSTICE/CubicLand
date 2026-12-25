using Commar.CubicLand.Cube;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Commar.CubicLand.Editor
{
    [CustomEditor(typeof(CubeObject))]
    public class CubeObjectDrawer : UnityEditor.Editor
    {
        private static readonly PropertyInfo _hpProperty = typeof(StatusValue).GetProperty(nameof(StatusValue.HP));

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();

            CubeObject cube = (CubeObject)target;
            if (!Application.IsPlaying(cube) || cube.CubeData == null)
            {
                EditorGUILayout.HelpBox("플레이 중 큐브가 초기화되면 스탯이 표시됩니다.", MessageType.Info);
                return;
            }

            StatusValue status = cube.CubeData.StatusValue;
            EditorGUILayout.LabelField("현재 스탯", EditorStyles.boldLabel);
            DrawHP(cube, status);
            EditorGUILayout.LabelField("방어력", status.Armor.ToString());
            EditorGUILayout.LabelField("공격력", status.Attack.ToString());
            EditorGUILayout.LabelField("파츠 질량 (피해 계산)", cube.Mass.ToString());

            StatusPoint points = cube.CubeData.StatusPoint;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("강화 포인트", EditorStyles.boldLabel);
            points.HP = DrawPoint("HP", points.HP);
            points.Armor = DrawPoint("방어", points.Armor);
            points.Attack = DrawPoint("공격", points.Attack);
            if (points.Equals(cube.CubeData.StatusPoint))
                return;

            // 강화에 따른 자동 회복 없이 기존 체력을 새 최대 HP 이내로 유지함.
            int hp = status.HP;
            cube.CubeData.EnhanceStatus(points);
            status = cube.CubeData.StatusValue;
            hp = Mathf.Min(hp, status.MaxHP);
            if (status.HP != hp)
                _hpProperty.SetValue(status, hp);
            cube.UpdateCubeObject();
        }

        private static void DrawHP(CubeObject cube, StatusValue status)
        {
            int maxHP = status.MaxHP;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("HP", GUILayout.ExpandWidth(false));
            EditorGUI.BeginChangeCheck();
            int hp = EditorGUILayout.IntSlider(status.HP, 1, maxHP);
            bool changed = EditorGUI.EndChangeCheck();
            GUILayout.Label($"/ {maxHP}", GUILayout.ExpandWidth(false));
            EditorGUILayout.EndHorizontal();

            if (!changed || hp == status.HP)
                return;

            _hpProperty.SetValue(status, hp);
            cube.UpdateCubeObject();
        }

        private static int DrawPoint(string label, int value)
        {
            float size = EditorGUIUtility.singleLineHeight;
            float width = EditorStyles.numberField.CalcSize(new GUIContent(value.ToString())).x + 4f;

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(label);
            if (GUILayout.Button("-", GUILayout.Width(size), GUILayout.Height(size)) && value > 0)
                value--;
            value = EditorGUILayout.IntField(value, GUILayout.Width(Mathf.Max(size, width)));
            if (GUILayout.Button("+", GUILayout.Width(size), GUILayout.Height(size)) && value < int.MaxValue)
                value++;
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            return value;
        }
    }
}