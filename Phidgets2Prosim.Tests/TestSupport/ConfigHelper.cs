using System;
using System.IO;
using YamlDotNet.Serialization;

namespace Phidgets2Prosim.Tests
{
    internal static class Yaml
    {
        /// <summary>Same deserializer settings ConfigRepository.Load uses.</summary>
        public static Config Parse(string yaml) =>
            new DeserializerBuilder().IgnoreUnmatchedProperties().Build().Deserialize<Config>(yaml);

        /// <summary>
        /// Path of a file in the app's repository folder: found by walking up to Phidgets2Prosim.csproj from the test output
        /// folder, or else from this source file (when the tests are built to a folder outside the repository).
        /// </summary>
        public static string RepoFile(string name) => Path.Combine(RepoRoot(), name);

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
        {
            foreach (var start in new[] { AppDomain.CurrentDomain.BaseDirectory, Path.GetDirectoryName(sourceFile) })
            {
                if (string.IsNullOrEmpty(start)) continue;
                var dir = new DirectoryInfo(start);
                while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Phidgets2Prosim.csproj"))) dir = dir.Parent;
                if (dir != null) return dir.FullName;
            }
            throw new FileNotFoundException("Could not locate the repository root from " + AppDomain.CurrentDomain.BaseDirectory);
        }
    }

    /// <summary>Runs a test inside an empty temp directory (ConfigRepository reads/writes "config.yaml" in the current directory).</summary>
    internal sealed class TempWorkDir : IDisposable
    {
        public string Dir { get; }
        private readonly string _previous;

        public TempWorkDir()
        {
            _previous = Directory.GetCurrentDirectory();
            Dir = Path.Combine(Path.GetTempPath(), "p2p_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            Directory.SetCurrentDirectory(Dir);
        }

        public string File(string name) => Path.Combine(Dir, name);

        public void Dispose()
        {
            Directory.SetCurrentDirectory(_previous);
            try { Directory.Delete(Dir, true); } catch { }
        }
    }
}
