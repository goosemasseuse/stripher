using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Stripher.Core;

/// <summary>
/// Leaves a template-level property out of share codes and duplicates (0.4.0). Use it only for things that belong to this player or
/// this template's past rather than to the strip routine: ids, links to the player's own Glamourer designs, gil saved up in pots.
/// Everything else on <see cref="StripTemplate"/> (and the objects it holds) is shared automatically, so a setting added later is
/// included without touching this file.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NotSharedAttribute : Attribute;

/// <summary>
/// Stripher codes (0.4.0): a strip template packed into one line of text, the way Glamourer, Penumbra and Honorific share theirs.
/// The code is "STRIPHER2:" (0.6.0; "STRIPHER1:" before, still imported) followed by Base64 of the gzipped JSON of a <see cref="SharePayload"/>. The JSON is made by reflection
/// over every public property, like the config file, minus the ones marked <see cref="NotSharedAttribute"/> and the [JsonIgnore]
/// ones. A code made by an older version still imports: settings it doesn't have take their defaults.
/// </summary>
public static class TemplateShare
{
    /// <summary>
    /// 0.6.0: "STRIPHER2:", for templates with a Strip Order of stages. Older versions say a "STRIPHER2:" code is from a newer version
    /// instead of importing it without its Strip Order. "STRIPHER1:" codes still import, and their slot list is converted.
    /// </summary>
    public const string Prefix        = "STRIPHER2:";

    public const string OldPrefix     = "STRIPHER1:";
    /// <summary> Exported files are .strip; .stripher (the first 0.4.0 test build) still imports. </summary>
    public const string FileExtension = ".strip";

    public const string OldFileExtension = ".stripher";

    /// <summary> What a code carries: the template, and the consent policies its thresholds use. </summary>
    public sealed class SharePayload
    {
        /// <summary> Raised only if a later version changes the meaning of what's here, so it can convert old codes. </summary>
        public int Format { get; set; } = 2;

        /// <summary> The Stripher version that made the code (for the import message only). </summary>
        public string? MadeWith { get; set; }

        public StripTemplate? Template { get; set; }

        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<ConsentPolicy> Policies { get; set; } = [];
    }

    private sealed class ShareResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            var p = base.CreateProperty(member, memberSerialization);
            if (member.GetCustomAttribute<NotSharedAttribute>() != null)
                p.Ignored = true;
            return p;
        }
    }

    private static readonly JsonSerializerSettings Settings = new()
    {
        ContractResolver       = new ShareResolver(),
        NullValueHandling      = NullValueHandling.Ignore,
        DefaultValueHandling   = DefaultValueHandling.Include,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Formatting             = Formatting.None,
    };

    /// <summary> The template as share JSON: every shared setting, nothing marked [NotShared]. </summary>
    public static string ToJson(StripTemplate t)
        => JsonConvert.SerializeObject(t, Settings);

    /// <summary>
    /// A full copy of a template through the share JSON, so it always has every shared setting, including ones added later. It gets a
    /// new id and no automation links; its pots start empty.
    /// </summary>
    public static StripTemplate Copy(StripTemplate t)
    {
        var copy = JsonConvert.DeserializeObject<StripTemplate>(ToJson(t), Settings)!;
        copy.Id              = Guid.NewGuid();
        copy.AutomationLinks = [];
        copy.Normalize();
        return copy;
    }

    public static string Export(StripTemplate t, IEnumerable<ConsentPolicy> policies, string version)
        => Pack(Prefix, new SharePayload { MadeWith = version, Template = t, Policies = policies.ToList() });

    /// <summary> prefix + Base64(gzip(JSON)). Also used by <see cref="PolicyShare"/>. </summary>
    internal static string Pack(string prefix, object payload)
    {
        var json    = JsonConvert.SerializeObject(payload, Settings);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, true))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            gz.Write(bytes, 0, bytes.Length);
        }

        return prefix + Convert.ToBase64String(ms.ToArray());
    }

    /// <summary> Reads what <see cref="Pack"/> made. Null when it isn't valid; the caller has checked the prefix. </summary>
    internal static T? Unpack<T>(string code, string prefix) where T : class
    {
        var bytes = Convert.FromBase64String(code[prefix.Length..]);
        using var gz     = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        return JsonConvert.DeserializeObject<T>(reader.ReadToEnd(), Settings);
    }

    /// <summary> Reads a code (spaces and line breaks are ignored). Throws <see cref="FormatException"/> with a readable message when it isn't one. </summary>
    public static SharePayload Import(string text)
    {
        var code = new string((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (code.StartsWith(PolicyShare.PrefixRoot, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("That's a consent policy code. Import it on the Consent tab.");
        var prefix = code.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? Prefix
            : code.StartsWith(OldPrefix, StringComparison.OrdinalIgnoreCase) ? OldPrefix : null;
        if (prefix == null)
            throw new FormatException(code.StartsWith("STRIPHER", StringComparison.OrdinalIgnoreCase)
                ? "This Stripher code was made by a newer version of Stripher. Update Stripher to import it."
                : "That isn't a Stripher code. Stripher codes start with \"STRIPHER2:\" (or \"STRIPHER1:\" from before 0.6.0).");

        SharePayload? payload;
        try
        {
            payload = Unpack<SharePayload>(code, prefix);
        }
        catch (Exception ex)
        {
            throw new FormatException("The Stripher code is damaged or incomplete. Copy it again, all of it.", ex);
        }

        if (payload?.Template == null)
            throw new FormatException("The Stripher code has no template in it.");

        payload.Template.Id              = Guid.NewGuid();
        payload.Template.AutomationLinks = [];
        payload.Policies                 = (payload.Policies ?? []).Where(p => p != null).ToList();
        payload.Template.Normalize();
        return payload;
    }
}
