using UnityEditor;
using UnityEngine;

namespace ActiveRagdolls.Editor
{
    /// <summary>Editor window that builds an active ragdoll from a humanoid character in the scene.</summary>
    public class RagdollBuilderWindow : EditorWindow
    {
        [SerializeField] Animator source;
        [SerializeField] RagdollBuildSettings settings = new RagdollBuildSettings();
        SerializedObject so;

        [MenuItem("Tools/Active Ragdolls/Ragdoll Builder")]
        public static void Open()
        {
            var w = GetWindow<RagdollBuilderWindow>("Ragdoll Builder");
            if (Selection.activeGameObject != null) w.source = Selection.activeGameObject.GetComponentInChildren<Animator>();
            w.Show();
        }

        [MenuItem("GameObject/Active Ragdolls/Build Active Ragdoll", false, 20)]
        static void BuildFromSelection()
        {
            var go = Selection.activeGameObject;
            var animator = go != null ? go.GetComponentInChildren<Animator>() : null;
            if (animator == null) { EditorUtility.DisplayDialog("Active Ragdolls", "Select a humanoid character with an Animator.", "OK"); return; }
            BuildWithUndo(animator, new RagdollBuildSettings());
        }

        void OnEnable() => so = new SerializedObject(this);

        void OnGUI()
        {
            so.Update();
            EditorGUILayout.HelpBox(
                "Select a humanoid character in the scene (an Animator with a valid Humanoid avatar). " +
                "The character stays as the animated target, a copy becomes the visible skeleton, and a separate set of " +
                "rigidbodies with anatomical joints (colliders and masses fitted to the skinned mesh) is simulated. An ActiveRagdoll " +
                "on a new parent object connects them.",
                MessageType.Info);
            EditorGUILayout.PropertyField(so.FindProperty(nameof(source)), new GUIContent("Humanoid Character"));
            EditorGUILayout.PropertyField(so.FindProperty(nameof(settings)), true);
            so.ApplyModifiedProperties();

            string problem = null;
            if (source == null) problem = "Assign a character.";
            else if (EditorUtility.IsPersistent(source)) problem = "Use an instance in the scene, not a prefab asset.";
            else if (!source.isHuman || source.avatar == null || !source.avatar.isValid) problem = "The Animator needs a valid Humanoid avatar (set Animation Type to Humanoid in the model's import settings).";
            if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.Warning);

            using (new EditorGUI.DisabledScope(problem != null || Application.isPlaying))
                if (GUILayout.Button("Build Active Ragdoll", GUILayout.Height(28)))
                    BuildWithUndo(source, settings);
        }

        static void BuildWithUndo(Animator animator, RagdollBuildSettings s)
        {
            var oldParent = animator.transform.parent;
            ActiveRagdoll ragdoll;
            try { ragdoll = RagdollBuilder.Build(animator, s); }
            catch (System.ArgumentException e) { EditorUtility.DisplayDialog("Active Ragdolls", e.Message, "OK"); return; }

            // Record as: create the new root, then move the character under it, so Undo restores both.
            int group = Undo.GetCurrentGroup();
            animator.transform.SetParent(oldParent, true);
            Undo.RegisterCreatedObjectUndo(ragdoll.gameObject, "Build Active Ragdoll");
            Undo.SetTransformParent(animator.transform, ragdoll.transform, "Build Active Ragdoll");
            animator.transform.SetSiblingIndex(0);
            Undo.CollapseUndoOperations(group);
            Selection.activeGameObject = ragdoll.gameObject;
            var problems = ragdoll.Validate();
            Debug.Log(problems.Count == 0
                ? $"[Active Ragdolls] Built '{ragdoll.name}'."
                : $"[Active Ragdolls] Built '{ragdoll.name}' with warnings:\n- " + string.Join("\n- ", problems), ragdoll);
        }
    }
}
