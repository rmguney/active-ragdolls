using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ActiveRagdolls.Editor
{
    [CustomEditor(typeof(ActiveRagdoll))]
    public class ActiveRagdollEditor : UnityEditor.Editor
    {
        List<string> lastReport;
        float testImpulse = 60f;

        public override void OnInspectorGUI()
        {
            var ragdoll = (ActiveRagdoll)target;
            DrawDefaultInspector();
            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(Application.isPlaying))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Auto Detect", "Fill Target, Physical Root and Visual Root from the children.")))
                {
                    Undo.RecordObject(ragdoll, "Auto Detect");
                    ragdoll.AutoDetect();
                    EditorUtility.SetDirty(ragdoll);
                }
                if (GUILayout.Button(new GUIContent("Auto Map", "Pair every rigidbody with the animated and visible bones of the same name.")))
                {
                    Undo.RecordObject(ragdoll, "Auto Map Bones");
                    lastReport = ragdoll.AutoMap();
                    if (lastReport.Count == 0) lastReport.Add("Mapped without problems.");
                    EditorUtility.SetDirty(ragdoll);
                }
                if (GUILayout.Button("Validate"))
                {
                    lastReport = ragdoll.Validate();
                    if (lastReport.Count == 0) lastReport.Add("No problems found.");
                }
            }

            if (lastReport != null)
                foreach (var line in lastReport)
                    EditorGUILayout.HelpBox(line, line.StartsWith("No problems") || line.StartsWith("Mapped") ? MessageType.Info : MessageType.Warning);

            if (!Application.isPlaying || !ragdoll.IsInitialized) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("State", $"{ragdoll.State} ({ragdoll.StateTime:F1} s)");
            EditorGUILayout.LabelField("Pose distance / angle", $"{ragdoll.PoseDistance:F2} m / {ragdoll.PoseAngle:F0}°");
            EditorGUILayout.LabelField("State muscle / pin", $"{ragdoll.StateMuscleWeight:F2} / {ragdoll.StatePinWeight:F2}");
            EditorGUILayout.LabelField("Total mass", $"{ragdoll.TotalMass:F1} kg");
            foreach (var b in ragdoll.Bones)
                if (b != null && (b.PinState < 0.99f || b.MuscleState < 0.99f))
                    EditorGUILayout.LabelField("  " + b.name, $"pin {b.PinState:F2}  muscle {b.MuscleState:F2}");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Stagger")) ragdoll.Stagger();
                if (GUILayout.Button("Fall")) ragdoll.Fall();
                if (GUILayout.Button("Get Up")) ragdoll.GetUp();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                testImpulse = EditorGUILayout.FloatField("Push (N·s)", testImpulse);
                if (GUILayout.Button("Push Upper Body"))
                {
                    var dir = ragdoll.Target != null ? -ragdoll.Target.forward : Vector3.back;
                    ragdoll.ApplyImpulse(HumanBodyBones.Chest, dir * testImpulse);
                }
            }
            Repaint();
        }
    }
}
