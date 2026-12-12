using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DogRace.EditorTools
{
    /// <summary>
    /// Builds the whole game (materials, rig fix, clips, prefabs, Backyard scene) automatically the first time
    /// the scripts load and the scene does not exist yet, then opens the scene ready to press Play.
    /// </summary>
    [InitializeOnLoad]
    static class DogRaceAutoBuild
    {
        public const string ScenePath = DogRaceSetup.Root + "/Scenes/Backyard.unity";
        const string TriedKey = "DogRace.AutoBuildTried";

        static DogRaceAutoBuild()
        {
            if (Application.isBatchMode || File.Exists(ScenePath) || SessionState.GetBool(TriedKey, false)) return;
            EditorApplication.delayCall += Run;
        }

        static void Run()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += Run;
                return;
            }
            SessionState.SetBool(TriedKey, true);
            EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
            Debug.Log("[DogRace] Backyard scene missing - building the game now...");
            try { DogRaceSetup.BuildAll(); }
            catch (System.Exception e) { Debug.LogException(e); }
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath);
                Debug.Log("[DogRace] Built and opened " + ScenePath + " - press Play.");
            }
        }
    }
}
