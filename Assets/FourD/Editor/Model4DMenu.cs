using UnityEditor;
using UnityEngine;

namespace FourD
{
    /// <summary>Right-click models in the Hierarchy: 4D > Convert to 4D.</summary>
    static class Model4DMenu
    {
        [MenuItem("GameObject/4D/Convert to 4D (Extrude)", false, 10)]
        static void Extrude(MenuCommand c) => Convert(c, Lift4D.Extrude);
        [MenuItem("GameObject/4D/Convert to 4D (Inflate)", false, 11)]
        static void Inflate(MenuCommand c) => Convert(c, Lift4D.Inflate);
        [MenuItem("GameObject/4D/Convert to 4D (Revolve)", false, 12)]
        static void Revolve(MenuCommand c) => Convert(c, Lift4D.Revolve);

        [MenuItem("GameObject/4D/Add 4D Motion", false, 30)]
        static void AddMotion(MenuCommand c)
        {
            var go = Target(c);
            if (go == null || go.GetComponent<Motion4D>() != null) return;
            if (go.GetComponent<Model4D>() == null) Convert(c, Lift4D.Extrude);
            if (go.GetComponent<Model4D>() != null) Undo.AddComponent<Motion4D>(go);
        }

        [MenuItem("GameObject/4D/Add 4D Sound", false, 31)]
        static void AddSound(MenuCommand c)
        {
            var go = Target(c);
            if (go != null && go.GetComponent<SoundSource4D>() == null) Undo.AddComponent<SoundSource4D>(go);
        }

        [MenuItem("GameObject/4D/Add 4D Collider", false, 32)]
        static void AddCollider(MenuCommand c)
        {
            var go = Target(c);
            if (go != null) Undo.AddComponent<Collider4D>(go);
        }

        // Unity runs a command once per selected object, each time passing that object.
        static GameObject Target(MenuCommand command) => command.context as GameObject ?? Selection.activeGameObject;

        static void Convert(MenuCommand command, Lift4D mode)
        {
            var go = Target(command);
            if (go == null) return;
            if (go.GetComponentInChildren<MeshFilter>() == null && go.GetComponentInChildren<SkinnedMeshRenderer>() == null)
            {
                Debug.LogWarning($"'{go.name}' has no 3D mesh to convert.", go);
                return;
            }
            foreach (var f in go.GetComponentsInChildren<MeshFilter>()) MakeReadable(f.sharedMesh);
            foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>()) MakeReadable(s.sharedMesh);

            var model = go.GetComponent<Model4D>();
            if (model == null) model = Undo.AddComponent<Model4D>(go);
            Undo.RecordObject(model, "Convert to 4D");
            model.conversion = mode;
            model.animated = go.GetComponentInChildren<Animator>() != null || go.GetComponentInChildren<Animation>() != null;
            EditorUtility.SetDirty(model);
        }

        static void MakeReadable(Mesh mesh)
        {
            if (mesh == null || mesh.isReadable) return;
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mesh)) is ModelImporter importer)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }
    }
}
