using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using CS2Od.Ui;
using CS2Od;

// Game-free host of the OD panel's data layer: self test + fixture dump, and a small web server for the browser preview.
internal static class Program
{
    private static int _fails;
    private static int _checks;

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok)
        {
            _fails++;
            Console.WriteLine("FAIL " + what);
        }
    }

    private static object J(string text) => OdJsonReader.Parse(text);

    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--serve")
            return Serve(args);
        return SelfTest(args);
    }

    // ---------------------------------------------------------------------------------------------- self test
    private static int SelfTest(string[] args)
    {
        string dump = null;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--dump")
                dump = args[i + 1];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        IOdUiData data = new OdUiDataSynthetic();
        string days = data.Days();
        Console.WriteLine("synthetic built + days in " + sw.ElapsedMilliseconds + " ms");
        object d = J(days);
        Check(OdJsonReader.Get(d, "error") == null, "days has no error");
        var dayList = OdJsonReader.Get(d, "days") as List<object>;
        Check(dayList != null && dayList.Count == 4, "four synthetic days");

        string matrix = data.Matrix("{\"day\":\"latest\",\"by\":[\"class\"],\"top\":500}");
        object m = J(matrix);
        Check(OdJsonReader.Get(m, "error") == null, "matrix ok");
        var rows = OdJsonReader.Get(m, "rows") as List<object>;
        Check(rows != null && rows.Count > 20, "matrix has rows");
        Check(OdJsonReader.Get(m, "zones") is List<object> zl && zl.Count >= 10, "matrix lists zones");
        Console.WriteLine("matrix bytes " + matrix.Length + " rows " + (rows == null ? -1 : rows.Count));

        string byMany = data.Matrix("{\"day\":\"21-23\",\"by\":[\"class\",\"purpose\",\"o_type\",\"d_type\",\"slice\"],\"top\":5000}");
        Console.WriteLine("matrix by 5 dims, 3 days, top 5000: bytes " + byMany.Length);
        Check(OdJsonReader.Get(J(byMany), "error") == null, "matrix by many dims ok");
        byMany = data.Matrix("{\"day\":\"21-23\",\"by\":[\"class\",\"purpose\",\"o_type\",\"d_type\",\"slice\"],\"top\":1500}");   // the fixture is the smaller one

        string filtered = data.Matrix("{\"day\":\"latest\",\"o_type\":[\"res\"],\"d_type\":[\"commercial\",\"office\"],\"class\":[\"car\"],\"slice\":\"3-4\",\"by\":[\"class\"]}");
        object fm = J(filtered);
        Check(OdJsonReader.Get(fm, "error") == null, "typology filter ok: " + filtered.Substring(0, Math.Min(120, filtered.Length)));
        var frows = OdJsonReader.Get(fm, "rows") as List<object>;
        Check(frows != null && frows.Count > 0, "typology filter keeps rows");

        string spider = data.Spider("{\"zone\":\"Downtown\",\"direction\":\"both\",\"top_n\":8,\"radar\":\"top\"}");
        object sp = J(spider);
        Check(OdJsonReader.Get(sp, "error") == null, "spider ok");
        Check(OdJsonReader.Get(sp, "out") is List<object> so && so.Count >= 5, "spider out partners");
        Check(OdJsonReader.Get(sp, "radar") is Dictionary<string, object> rd && rd.Count >= 3, "spider radar blocks");

        string cmp = data.Compare("{\"day_a\":\"21\",\"day_b\":\"22\",\"top\":50}");
        object cm = J(cmp);
        Check(OdJsonReader.Get(cm, "error") == null, "compare ok");
        Check(OdJsonReader.Get(cm, "rows") is List<object> cr && cr.Count > 5, "compare rows");

        string st = data.Status();
        Check(OdJsonReader.Get(J(st), "enabled") is bool, "status has enabled");
        object stj = J(st);
        Check(OdJsonReader.Get(OdJsonReader.Get(stj, "city"), "name") as string == "Demo city" && OdJsonReader.Get(stj, "max_disk_mb") is double, "status names the city and the disk cap");
        object daysj = J(days);
        Check(OdJsonReader.Get(OdJsonReader.Get(daysj, "city"), "name") as string == "Demo city" && OdJsonReader.Get(daysj, "branches") is List<object> bl && bl.Count == 1, "days names the city and lists one timeline");
        string cities = data.Cities();
        object cj = J(cities);
        Check(OdJsonReader.Get(cj, "cities") is List<object> cl && cl.Count == 1 && OdJsonReader.B(OdJsonReader.Get(cl[0], "current")), "the demo store lists one city: " + cities);
        string delDemo = data.SetRecorder("{\"delete_city\":\"all\",\"confirm\":\"delete_city\"}");
        Check(OdJsonReader.Get(J(delDemo), "error") != null, "the demo city cannot be deleted");
        string set = data.SetRecorder("{\"enabled\":false}");
        Check(OdJsonReader.Get(J(set), "error") == null, "recorder set ok: " + set.Substring(0, Math.Min(100, set.Length)));
        Check(OdJsonReader.Get(J(data.Status()), "enabled") is bool eb && !eb, "recorder switched off");
        data.SetRecorder("{\"enabled\":true}");

        string bad = data.Matrix("{\"day\":\"zzz\"}");
        Check(OdJsonReader.Get(J(bad), "error") != null, "bad day gives an error reply");
        string bad2 = data.Matrix("not json");
        Check(OdJsonReader.Get(J(bad2), "kind") as string == "bad_request", "bad json gives bad_request");
        string unknown = data.Spider("{\"zone\":\"Nowhere\"}");
        Console.WriteLine("unknown zone reply: " + unknown.Substring(0, Math.Min(160, unknown.Length)));
        string nodata = data.Matrix("{\"day\":\"500\"}");
        Console.WriteLine("missing day reply: " + nodata.Substring(0, Math.Min(200, nodata.Length)));

        IOdUiData off = new OdUiDataService("real", () => null);
        Check(OdJsonReader.Get(J(off.Matrix("{}")), "kind") as string == "unavailable", "no module gives unavailable");

        // export
        string dir = Path.Combine(Path.GetTempPath(), "od_ui_export_" + Guid.NewGuid().ToString("N"));
        string ex = OdUiExport.Write(dir, "csv", "od table ../x", "a,b\n1,2\n", new DateTime(2026, 11, 28, 1, 2, 3));
        object eo = J(ex);
        Check(OdJsonReader.B(OdJsonReader.Get(eo, "ok")) && File.Exists(OdJsonReader.S(OdJsonReader.Get(eo, "path"))), "export writes a file");
        Check(Path.GetFileName(OdJsonReader.S(OdJsonReader.Get(eo, "path"))) == "od_table___x_20261128_010203.csv", "export file name is sanitised: " + ex);
        Check(!OdJsonReader.B(OdJsonReader.Get(J(OdUiExport.Write(dir, "exe", "a", "x", DateTime.Now)), "ok")), "export rejects other kinds");
        try { Directory.Delete(dir, true); } catch (IOException) { }

        // query parsing
        Dictionary<string, string> q = OdUiQuery.Parse("{\"class\":[\"car\",\"bus\"],\"origin\":[\"A, B\",\"C\"],\"min\":5,\"internal\":false,\"x\":null}");
        Check(q["class"] == "car,bus" && q["origin"] == "A, B;C" && q["min"] == "5" && q["internal"] == "0" && !q.ContainsKey("x"), "query flattening");

        if (dump != null)
        {
            Directory.CreateDirectory(dump);
            File.WriteAllText(Path.Combine(dump, "days.json"), days);
            File.WriteAllText(Path.Combine(dump, "cities.json"), cities);
            File.WriteAllText(Path.Combine(dump, "matrix.json"), matrix);
            File.WriteAllText(Path.Combine(dump, "matrix_by_many.json"), byMany);
            File.WriteAllText(Path.Combine(dump, "matrix_filtered.json"), filtered);
            File.WriteAllText(Path.Combine(dump, "spider.json"), spider);
            File.WriteAllText(Path.Combine(dump, "compare.json"), cmp);
            File.WriteAllText(Path.Combine(dump, "status.json"), data.Status());
            File.WriteAllText(Path.Combine(dump, "error.json"), bad);
            File.WriteAllText(Path.Combine(dump, "spider_unknown.json"), unknown);
            Console.WriteLine("fixtures written to " + dump);
        }
        Console.WriteLine(_fails == 0 ? "ODUI OK " + _checks : "ODUI FAILED " + _fails + " of " + _checks);
        return _fails == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------------------------------------- preview server
    private static int Serve(string[] args)
    {
        int port = args.Length > 1 ? int.Parse(args[1]) : 5178;
        string root = FindRoot();
        string exportDir = Path.Combine(Path.GetTempPath(), "od_ui_preview_exports");
        IOdUiData data = new OdUiDataSynthetic();
        var l = new HttpListener();
        l.Prefixes.Add("http://127.0.0.1:" + port + "/");
        l.Start();
        Console.WriteLine("OD panel preview on http://127.0.0.1:" + port + "/preview/index.html (root " + root + ", exports to " + exportDir + ")");
        while (true)
        {
            HttpListenerContext c = l.GetContext();
            try { Handle(c, root, data, exportDir); }
            catch (Exception ex)
            {
                try { Reply(c, 500, "text/plain", ex.Message); } catch (Exception) { }
            }
        }
    }

    private static string FindRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir, "package.json")) && Directory.Exists(Path.Combine(dir, "preview")))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return Directory.GetCurrentDirectory();
    }

    private static void Reply(HttpListenerContext c, int code, string type, string text)
    {
        byte[] b = Encoding.UTF8.GetBytes(text);
        ReplyBytes(c, code, type, b);
    }

    private static void ReplyBytes(HttpListenerContext c, int code, string type, byte[] b)
    {
        c.Response.StatusCode = code;
        c.Response.ContentType = type;
        c.Response.Headers["Cache-Control"] = "no-store";
        c.Response.ContentLength64 = b.Length;
        c.Response.OutputStream.Write(b, 0, b.Length);
        c.Response.Close();
    }

    private static string Mime(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".html": return "text/html; charset=utf-8";
            case ".js": case ".mjs": return "text/javascript; charset=utf-8";
            case ".css": return "text/css; charset=utf-8";
            case ".json": return "application/json; charset=utf-8";
            case ".svg": return "image/svg+xml";
            default: return "application/octet-stream";
        }
    }

    private static void Handle(HttpListenerContext c, string root, IOdUiData data, string exportDir)
    {
        string path = c.Request.Url.AbsolutePath;
        if (path.StartsWith("/api/", StringComparison.Ordinal))
        {
            string body;
            using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8))
                body = r.ReadToEnd();
            string reply;
            switch (path.Substring(5))
            {
                case "days": reply = data.Days(); break;
                case "cities": reply = data.Cities(); break;
                case "matrix": reply = data.Matrix(body); break;
                case "spider": reply = data.Spider(body); break;
                case "compare": reply = data.Compare(body); break;
                case "status": reply = data.Status(); break;
                case "recorder": reply = data.SetRecorder(body); break;
                case "export":
                    {
                        object o = J(body);
                        reply = OdUiExport.Write(exportDir, OdJsonReader.S(OdJsonReader.Get(o, "kind")), OdJsonReader.S(OdJsonReader.Get(o, "stem")), OdJsonReader.S(OdJsonReader.Get(o, "content")), DateTime.Now);
                        break;
                    }
                case "source": reply = "{\"source\":\"" + data.Source + "\"}"; break;
                default: Reply(c, 404, "text/plain", "no such api"); return;
            }
            Reply(c, 200, "application/json; charset=utf-8", reply);
            return;
        }
        string rel = path == "/" ? "/preview/index.html" : path;
        string full = Path.GetFullPath(Path.Combine(root, rel.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            Reply(c, 404, "text/plain", "not found: " + rel);
            return;
        }
        ReplyBytes(c, 200, Mime(full), File.ReadAllBytes(full));
    }
}
