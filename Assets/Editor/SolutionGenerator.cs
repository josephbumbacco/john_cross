using System;
using Unity.CodeEditor;
using UnityEditor;
using UnityEngine;

namespace JohnCross.EditorTools
{
    // Sets the external script editor and regenerates the .sln/.csproj files.
    // Headless: -batchmode -quit -executeMethod JohnCross.EditorTools.SolutionGenerator.Generate -editorPath "<devenv.exe>"
    public static class SolutionGenerator
    {
        public static void Generate()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-editorPath");
            if (i >= 0 && i + 1 < args.Length)
                CodeEditor.SetExternalScriptEditor(args[i + 1]);

            CodeEditor.CurrentEditor.SyncAll();
            Debug.Log($"[SolutionGenerator] Synced with {CodeEditor.CurrentEditorPath}");
        }
    }
}
