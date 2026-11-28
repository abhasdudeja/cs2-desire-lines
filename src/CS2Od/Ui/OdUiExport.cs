using System;
using System.IO;
using System.Text;
using CS2Od;

namespace CS2Od.Ui
{
    /// <summary>Writes the panel's CSV / JSON exports under a data directory (game: ModsData/CS2Od/od_exports). Game-free; never throws.</summary>
    public static class OdUiExport
    {
        public const int MaxBytes = 32 * 1024 * 1024;

        /// <summary>Letters, digits, '-' and '_' only, at most 60 characters; "od_export" when nothing is left.</summary>
        public static string SafeStem(string stem)
        {
            var sb = new StringBuilder();
            foreach (char c in stem ?? string.Empty)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
                    sb.Append(c);
                else if (c == ' ' || c == '.')
                    sb.Append('_');
                if (sb.Length >= 60)
                    break;
            }
            return sb.Length == 0 ? "od_export" : sb.ToString();
        }

        /// <summary>kind is "csv" or "json". Returns {"ok":true,"kind","path","bytes"} or {"ok":false,"error"}.</summary>
        public static string Write(string directory, string kind, string stem, string content, DateTime now)
        {
            var w = new OdJsonWriter();
            try
            {
                string k = (kind ?? string.Empty).Trim().ToLowerInvariant();
                if (k != "csv" && k != "json")
                    throw new InvalidOperationException("kind must be csv or json");
                if (string.IsNullOrEmpty(directory))
                    throw new InvalidOperationException("no export directory");
                if (string.IsNullOrEmpty(content))
                    throw new InvalidOperationException("nothing to export (the view is empty)");
                byte[] bytes = new UTF8Encoding(false).GetBytes(content);
                if (bytes.Length > MaxBytes)
                    throw new InvalidOperationException("the export is larger than " + (MaxBytes / 1024 / 1024) + " MB");
                Directory.CreateDirectory(directory);
                string name = SafeStem(stem) + "_" + now.ToString("yyyyMMdd_HHmmss") + "." + k;
                string path = Path.Combine(directory, name);
                string tmp = path + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tmp, path);
                w.Obj().P("ok", true).P("kind", k).P("path", path).P("bytes", bytes.Length).EndObj();
            }
            catch (Exception ex)
            {
                w = new OdJsonWriter();
                w.Obj().P("ok", false).P("error", ex.Message).EndObj();
            }
            return w.ToString();
        }
    }
}
