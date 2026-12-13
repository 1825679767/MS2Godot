// The shader source hash in setup's pipeline warm-up key (scripts/PipelineWarmup.cs). Compiled two ways: by the game
// project's Ms2ShaderSourceHash target, as an inline task (RoslynCodeTaskFactory, against netstandard) that puts the hash
// in the game assembly's metadata, and by Ms2.Formats.Tests with MS2_NO_MSBUILD_TASK, which tests the hash. The game
// project itself does not compile it (Compile Remove="msbuild/**").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ms2Godot.Build
{
    /// <summary>
    /// The sources the game's pipelines are made from: the shader files and the C# files that hold shader code in their
    /// strings (spatial, canvas and sky shaders made in code, the compute shaders, the defines put into a shader file's
    /// code). A C# file holds shader code when a string in it starts with "shader_type ", "#version " or "#define ".
    /// The hash is over the files' paths, relative to the project and with '/', and their text with "\n" line ends, in
    /// path order, so builds on any system and checkout of the same sources agree; a change to any of those files, a file
    /// added or one taken away changes it. For a C# file the text is only its shader-like string literals (<see cref="Literals"/>),
    /// so a change to a log line, a comment or the code around the strings keeps the hash.
    /// </summary>
    public static class ShaderSources
    {
        static readonly string[] Markers = { "\"shader_type ", "\"#version ", "\"#define " };

        /// <summary>The file at <paramref name="path"/> with <paramref name="text"/> is one of the sources.</summary>
        public static bool IsSource(string path, string text) =>
            !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || Markers.Any(m => text.IndexOf(m, StringComparison.Ordinal) >= 0);

        /// <summary>
        /// The shader-like string literals of C# <paramref name="text"/>, in order, joined by "\n\0": those that hold a line
        /// break (a verbatim or raw literal across lines) or a "\n" escape, and those that start with one of the markers
        /// (the code of a one-line shader or a define). Comments and char literals are skipped. An interpolated literal
        /// counts with its holes as written.
        /// </summary>
        public static string Literals(string text)
        {
            var found = new List<string>();
            int n = text.Length, i = 0;
            while (i < n)
            {
                char c = text[i];
                if (c == '/' && i + 1 < n && text[i + 1] == '/')
                {
                    while (i < n && text[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < n && text[i + 1] == '*')
                {
                    int e = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = e < 0 ? n : e + 2;
                    continue;
                }
                if (c == '\'')
                {
                    int j = i + 1;
                    while (j < n && text[j] != '\'' && text[j] != '\n') j += text[j] == '\\' ? 2 : 1;
                    i = j + 1;
                    continue;
                }
                if (c != '"') { i++; continue; }
                bool verbatim = i > 0 && (text[i - 1] == '@' || (text[i - 1] == '$' && i > 1 && text[i - 2] == '@'));
                var buf = new StringBuilder();
                int k = i;
                if (!verbatim && i + 2 < n && text[i + 1] == '"' && text[i + 2] == '"')
                {
                    // raw literal: up to the next run of three quotes
                    int e = text.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                    if (e < 0) e = n;
                    buf.Append(text, i + 3, e - i - 3);
                    k = e + 3;
                    while (k < n && text[k] == '"') k++;
                }
                else
                {
                    k = i + 1;
                    while (k < n)
                    {
                        char d = text[k];
                        if (verbatim)
                        {
                            if (d == '"')
                            {
                                if (k + 1 < n && text[k + 1] == '"') { buf.Append('"'); k += 2; continue; }
                                break;
                            }
                        }
                        else
                        {
                            if (d == '\\' && k + 1 < n) { buf.Append(d).Append(text[k + 1]); k += 2; continue; }
                            if (d == '"' || d == '\n') break;
                        }
                        buf.Append(d);
                        k++;
                    }
                    k++;
                }
                i = k;
                string lit = buf.ToString();
                if (lit.IndexOf("\\n", StringComparison.Ordinal) >= 0 || lit.IndexOf('\n') >= 0 || lit.IndexOf('\r') >= 0
                    || lit.StartsWith("shader_type ", StringComparison.Ordinal) || lit.StartsWith("#version ", StringComparison.Ordinal)
                    || lit.StartsWith("#define ", StringComparison.Ordinal))
                    found.Add(lit.Replace("\r\n", "\n"));
            }
            return string.Join("\n\0", found);
        }

        /// <summary>The hash of <paramref name="files"/> (paths relative to the project, and their text; the text of a .cs file is
        /// reduced to its <see cref="Literals"/>): 16 hex digits.</summary>
        public static string Hash(IEnumerable<KeyValuePair<string, string>> files)
        {
            var all = new StringBuilder();
            foreach (var f in files.Select(f => new KeyValuePair<string, string>(f.Key.Replace('\\', '/'), f.Value))
                                   .OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                string text = f.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? Literals(f.Value) : f.Value;
                all.Append(f.Key).Append('\n').Append(text.Replace("\r\n", "\n")).Append('\0');
            }
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(all.ToString()));
                return string.Concat(h.Take(8).Select(b => b.ToString("x2")));
            }
        }
    }

#if !MS2_NO_MSBUILD_TASK
    /// <summary>The game project's task: <see cref="ShaderSources.Hash"/> over those of <see cref="Files"/> that are
    /// sources and lie under <see cref="Root"/>.</summary>
    public sealed class Ms2ShaderSourceHash : Microsoft.Build.Utilities.Task
    {
        [Microsoft.Build.Framework.Required] public Microsoft.Build.Framework.ITaskItem[] Files { get; set; }
        [Microsoft.Build.Framework.Required] public string Root { get; set; }
        [Microsoft.Build.Framework.Output] public string Hash { get; set; }

        public override bool Execute()
        {
            string root = Path.GetFullPath(Root).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            var files = new List<KeyValuePair<string, string>>();
            foreach (string path in Files.Select(f => f.GetMetadata("FullPath")).Distinct(StringComparer.Ordinal))
            {
                if (!path.StartsWith(root, StringComparison.Ordinal) || !File.Exists(path)) continue;
                string text = File.ReadAllText(path);
                if (ShaderSources.IsSource(path, text)) files.Add(new KeyValuePair<string, string>(path.Substring(root.Length), text));
            }
            Hash = ShaderSources.Hash(files);
            Log.LogMessage(Microsoft.Build.Framework.MessageImportance.Low, $"shader source hash {Hash} over {files.Count} files");
            return true;
        }
    }
#endif
}
