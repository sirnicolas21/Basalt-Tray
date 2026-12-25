using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

// The models that Basalt can run, as Basalt lists them itself in docs\models\models.json: where each one is
// on Hugging Face, its pack files, and the options that Basalt recommends for it.
class Catalog
{
    public class Model
    {
        public string Name, Repo;       // Repo: owner/name on Hugging Face
        public string[] Packs;          // its files there: the same model, packed smaller or larger
        public string[] Kv;             // the KV cache kinds that Basalt recommends for it, the first one most
        public int Context;             // the context it recommends, in tokens. 0: none given
        public bool Images;             // it can read images
        public string Id, Successor;    // Successor: the Id of the model that Basalt names as the one after it, or null
        public bool Experts;            // a mixture of experts, not a dense model
        public bool ExpertsInRam;       // experts that the GPU has no room for can stay in RAM
        public string[] Inputs;         // what it reads: text, image, video, audio
        public int MaxContext, MaxGpus; // 0: not given
        public string Guide;            // its page in Basalt's docs\models folder, or null
        public override string ToString() { return Name; }
    }

    const string Hub = "https://huggingface.co/";
    public static string Source = "https://raw.githubusercontent.com/jesdga95/basalt/";
    public readonly List<Model> Models = new List<Model>();

    // A model that is not on Hugging Face, or has no files yet, is left out.
    public static Catalog Read(string json)
    {
        var c = new Catalog();
        var all = Web.Value(Json.Object(json), "models") as List<object> ?? new List<object>();
        foreach (Dictionary<string, object> d in all.OfType<Dictionary<string, object>>())
        {
            string name = Web.Value(d, "name") as string ?? Web.Value(d, "id") as string, pack = Web.Value(d, "pack") as string ?? "";
            string repo = pack.StartsWith(Hub, StringComparison.OrdinalIgnoreCase) ? pack.Substring(Hub.Length).Trim('/') : "";
            // The names become a web address and a file name here, so only plain ones are taken.
            string[] packs = Strings(Web.Value(d, "packs")).Where(p => Regex.IsMatch(p, Settings.FileForm)).ToArray();
            if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(repo, Settings.RepoForm) || packs.Length == 0) continue;
            var advice = Web.Value(d, "recommend") as Dictionary<string, object>;
            c.Models.Add(new Model
            {
                Name = name.Trim(), Repo = repo, Packs = packs,
                Kv = Strings(Web.Value(advice, "kv")).Where(k => Regex.IsMatch(k, @"^[\w.-]+$")).ToArray(),
                Context = Web.Value(advice, "context") is int n && n > 0 ? n : 0,
                Images = Strings(Web.Value(d, "input")).Contains("image"),
                Id = Web.Value(d, "id") as string ?? "", Successor = Web.Value(d, "successor") as string,
                Experts = Web.Value(d, "type") as string == "moe", ExpertsInRam = Web.Value(d, "expertsInRam") is bool inRam && inRam,
                Inputs = Strings(Web.Value(d, "input")).Where(i => Regex.IsMatch(i, @"^[a-z]+$")).ToArray(),
                MaxContext = Web.Value(d, "maxContext") is int most && most > 0 ? most : 0,
                MaxGpus = Web.Value(d, "maxGpus") is int cards && cards > 0 ? cards : 0,
                // The page's name becomes a file name here.
                Guide = Web.Value(d, "guide") is string guide && Regex.IsMatch(guide, Settings.FileForm) ? guide : null
            });
        }
        return c;
    }

    static IEnumerable<string> Strings(object list)
    {
        return (list as List<object> ?? new List<object>()).OfType<string>();
    }

    // The list of the Basalt that is installed in this folder. Null when there is none.
    public static Catalog Local(string root)
    {
        try
        {
            string file = Path.Combine(root, "current", "docs", "models", "models.json");
            return File.Exists(file) ? Read(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException) { return null; }
    }

    // The list of the newest release, from GitHub: for a folder where Basalt is not installed yet.
    // Null when it cannot be had.
    public static Catalog Newest()
    {
        try
        {
            string tag = Updater.NewestTag();
            return tag == null ? null : Read(Web.GetText(Source + tag + "/docs/models/models.json"));
        }
        catch (Exception e) when (e is HttpRequestException || e is IOException || e is JsonException) { return null; }
    }

    // The model with this repository and file. Several models can share a repository.
    public Model Find(string repo, string file)
    {
        List<Model> there = Models.Where(m => string.Equals(m.Repo, repo, StringComparison.OrdinalIgnoreCase)).ToList();
        return there.FirstOrDefault(m => m.Packs.Contains(file, StringComparer.OrdinalIgnoreCase)) ?? there.FirstOrDefault();
    }
}
