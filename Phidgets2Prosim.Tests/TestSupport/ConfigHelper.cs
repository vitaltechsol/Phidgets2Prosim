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

        /// <summary>Path of a file in the app's repository folder (found by walking up to Phidgets2Prosim.csproj).</summary>
        public static string RepoFile(string name)
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Phidgets2Prosim.csproj"))) dir = dir.Parent;
            if (dir == null) throw new FileNotFoundException("Could not locate the repository root from " + AppDomain.CurrentDomain.BaseDirectory);
            return Path.Combine(dir.FullName, name);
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
