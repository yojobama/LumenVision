using System;
using System.IO;

namespace Server
{
    // Remembers which saved graph profile is the one in use: the last one activated, or saved from the live graph. Kept as a one-line
    // ".active" file inside the profiles folder (the profile list only looks at *.json, so it never shows up as a profile). Only one graph
    // runs at a time, so a single name is all there is to remember. A name whose profile file is gone reads as none.
    public sealed class ActiveGraphMarker
    {
        private readonly string directory;

        public ActiveGraphMarker(string directory)
        {
            this.directory = directory;
        }

        private string MarkerPath => Path.Combine(directory, ".active");

        public string? Get()
        {
            try
            {
                if (!File.Exists(MarkerPath)) return null;
                string name = File.ReadAllText(MarkerPath).Trim();
                return name.Length > 0 && File.Exists(Path.Combine(directory, name + ".json")) ? name : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return null;
            }
        }

        public void Set(string name)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(MarkerPath, name);
        }
    }
}
