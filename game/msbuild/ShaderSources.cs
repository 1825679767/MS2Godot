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
    /// added or one taken away changes it. For a C# file the text is only its string literals as written (<see cref="Literals"/>),
    /// so a change to a comment or the code around the strings keeps the hash. Values that reach a shader from another
    /// file (constants, code that picks between literals) are not seen.
    /// </summary>
    public static class ShaderSources
    {
        static readonly string[] Markers = { "\"shader_type ", "\"#version ", "\"#define " };

        /// <summary>The file at <paramref name="path"/> with <paramref name="text"/> is one of the sources.</summary>
        public static bool IsSource(string path, string text) =>
            !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || Markers.Any(m => text.IndexOf(m, StringComparison.Ordinal) >= 0);

        /// <summary>
        /// Every string literal of C# <paramref name="text"/> as written (prefix, quotes, escapes and interpolation holes
        /// included), in order, joined by "\n\0". Comments and char literals are skipped.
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
                if (c == '\'') { i = Skip(text, i); continue; }
                if (c != '"') { i++; continue; }
                int start = i;
                while (start > 0 && (text[start - 1] == '$' || text[start - 1] == '@')) start--;
                int end = Skip(text, i);
                found.Add(text.Substring(start, end - start).Replace("\r\n", "\n"));
                i = end;
            }
            return string.Join("\n\0", found);
        }

        /// <summary>End (exclusive) of the char or string literal whose first quote is at <paramref name="i"/>: escapes,
        /// verbatim "" pairs, raw delimiters of any length and interpolation holes (with literals nested in them).</summary>
        static int Skip(string t, int i)
        {
            int n = t.Length;
            if (t[i] == '\'')
            {
                int j = i + 1;
                while (j < n && t[j] != '\'' && t[j] != '\n') j += t[j] == '\\' ? 2 : 1;
                return Math.Min(n, j + 1);
            }
            int p = i, dollars = 0;
            bool verbatim = false;
            while (p > 0 && (t[p - 1] == '$' || t[p - 1] == '@')) { p--; if (t[p] == '$') dollars++; else verbatim = true; }
            int q = 0;
            while (i + q < n && t[i + q] == '"') q++;
            if (!verbatim && q >= 3)
            {
                // raw literal: closes on a run of q quotes; a hole opens on `dollars` braces
                int k = i + q;
                while (k < n)
                {
                    if (t[k] == '"' && Run(t, k, '"') >= q) return k + q;
                    if (dollars > 0 && t[k] == '{' && Run(t, k, '{') >= dollars) { k = Hole(t, k + dollars); continue; }
                    k++;
                }
                return n;
            }
            int m = i + 1;
            while (m < n)
            {
                char d = t[m];
                if (verbatim)
                {
                    if (d == '"') { if (m + 1 < n && t[m + 1] == '"') { m += 2; continue; } return m + 1; }
                }
                else
                {
                    if (d == '\\') { m += 2; continue; }
                    if (d == '"' || d == '\n') return m + 1;
                }
                if (dollars > 0 && d == '{')
                {
                    if (m + 1 < n && t[m + 1] == '{') { m += 2; continue; }
                    m = Hole(t, m + 1);
                    continue;
                }
                m++;
            }
            return n;
        }

        static int Run(string t, int k, char ch)
        {
            int r = 0;
            while (k + r < t.Length && t[k + r] == ch) r++;
            return r;
        }

        /// <summary>From just inside an interpolation hole to just after its closing brace; nested literals skipped.</summary>
        static int Hole(string t, int k)
        {
            int depth = 0, n = t.Length;
            while (k < n)
            {
                char c = t[k];
                if (c == '"' || c == '\'') { k = Skip(t, k); continue; }
                if (c == '{' || c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (c == '}') { if (depth == 0) return k + 1; depth--; }
                k++;
            }
            return n;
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
