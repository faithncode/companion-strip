using System;
using System.IO;
using System.Web.Script.Serialization;

namespace CompanionStrip
{
    public sealed class Config
    {
        public const int ButtonCount = 8;

        public string Host { get; set; } = "127.0.0.1";
        public int HttpPort { get; set; } = 8000;
        public int SatellitePort { get; set; } = 16622;
        public int Page { get; set; } = 1;
        public int Row { get; set; } = 0;
        public int FirstColumn { get; set; } = 0;
        public int ButtonWidth { get; set; } = 64;
        public int ButtonHeight { get; set; } = 34;
        public bool StartWithWindows { get; set; } = true;
        public int? X { get; set; }
        public int? Y { get; set; }

        private static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "CompanionStrip", "config.json");
            }
        }

        public string Location(int index)
        {
            return Page + "/" + Row + "/" + (FirstColumn + index);
        }

        public static Config Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config();
            }
            catch (Exception)
            {
                // An unreadable file is kept aside so the next save does not destroy it.
                try { File.Copy(FilePath, FilePath + ".bad", true); }
                catch (Exception) { }
            }
            return new Config();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
            }
            catch (Exception)
            {
                // Losing the saved position must not interrupt a live show.
            }
        }

        public Config Clone()
        {
            return (Config)MemberwiseClone();
        }
    }
}
