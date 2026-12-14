using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.ImGuiNotification;
using Stripher.Core;

namespace Stripher.Windows;

/// <summary> Template share codes (0.4.0): the share button under the template list, and importing. </summary>
public sealed partial class ConfigWindow
{
    private readonly FileDialogManager _fileDialog = new();

    /// <summary> A template imported from a file, added on the next frame (the file dialog calls back outside the window's Draw). </summary>
    private string? _pendingImport;

    /// <summary> Template codes: bundle the consent policies the template uses (export), and add the ones a code has (import). Off by default. </summary>
    private bool _shareIncludePolicies;

    /// <summary> A policy imported from a file, added on the next frame. </summary>
    private string? _pendingPolicyImport;

    /// <summary> Policy codes: move local time windows into your time zone on import. On by default. </summary>
    private bool _policyConvertTimes = true;

    private const string ShareTemplateTip = "Share the selected template as a Stripher code, or import one (clipboard or file).";

    /// <summary> The share menu under the template list (opened by its footer button). </summary>
    private bool DrawSharePopup(ref StripTemplate selected)
    {
        var changed = false;
        if (_pendingImport is { } pending)
        {
            _pendingImport = null;
            changed |= ImportTemplate(pending, ref selected);
        }

        if (!ImGui.BeginPopup("##sharePopup"))
            return changed;

        ImGui.TextDisabled($"Template: {selected.Name}");
        if (ImGui.Selectable("Copy Stripher code to clipboard"))
        {
            ImGui.SetClipboardText(ExportCode(selected));
            Notify($"Copied the Stripher code for \"{selected.Name}\" to the clipboard.", NotificationType.Success);
        }

        if (ImGui.Selectable("Export to file..."))
        {
            var code     = ExportCode(selected);
            var shown    = selected.Name;
            var name     = string.Concat(shown.Split(Path.GetInvalidFileNameChars()));
            _fileDialog.SaveFileDialog("Export Stripher template", $"Stripher template{{{TemplateShare.FileExtension}}}", name,
                TemplateShare.FileExtension, (ok, path) =>
                {
                    if (!ok)
                        return;

                    try
                    {
                        File.WriteAllText(path, code + Environment.NewLine);
                        Notify($"Exported \"{shown}\" to {path}.", NotificationType.Success);
                    }
                    catch (Exception ex)
                    {
                        Notify($"Could not write {path}: {ex.Message}", NotificationType.Error);
                    }
                });
        }

        ImGui.Separator();
        if (ImGui.Selectable("Import from clipboard"))
            changed |= ImportTemplate(ImGui.GetClipboardText(), ref selected);

        if (ImGui.Selectable("Import from file..."))
            _fileDialog.OpenFileDialog("Import Stripher template", $"Stripher template{{{TemplateShare.FileExtension},{TemplateShare.OldFileExtension}}},.*", (ok, path) =>
            {
                if (!ok)
                    return;

                try
                {
                    _pendingImport = File.ReadAllText(path);
                }
                catch (Exception ex)
                {
                    Notify($"Could not read {path}: {ex.Message}", NotificationType.Error);
                }
            });

        ImGui.Separator();
        ImGui.Checkbox("Include Consent Policy", ref _shareIncludePolicies);
        Tooltip("Exporting: the consent policies the template's own thresholds use travel with the code, but never the players named in them: "
          + "a shared policy can't single anyone out.\n"
          + "Importing: the code's policies are added as new ones (numbered if you already have one with that name), never replacing yours.\n"
          + "Off: no policies go out or come in, and an imported template's thresholds use your Default policy.");

        ImGui.EndPopup();
        return changed;
    }

    // ------------------------------------------------------------------ consent policy codes

    private const string SharePolicyTip = "Share the selected policy as a code, or import one (clipboard or file). Named players are never shared.";

    /// <summary> The share menu under the policy list (opened by its footer button). </summary>
    private bool DrawPolicySharePopup(ref ConsentPolicy selected)
    {
        var changed = false;
        if (_pendingPolicyImport is { } pending)
        {
            _pendingPolicyImport = null;
            changed |= ImportPolicy(pending, ref selected);
        }

        if (!ImGui.BeginPopup("##sharePolicyPopup"))
            return changed;

        ImGui.TextDisabled($"Policy: {selected.Name}");
        if (ImGui.Selectable("Copy policy code to clipboard"))
        {
            ImGui.SetClipboardText(PolicyShare.Export(selected, VersionText()));
            Notify($"Copied the code for the policy \"{selected.Name}\" to the clipboard.", NotificationType.Success);
        }

        if (ImGui.Selectable("Export to file..."))
        {
            var code  = PolicyShare.Export(selected, VersionText());
            var shown = selected.Name;
            var name  = string.Concat(shown.Split(Path.GetInvalidFileNameChars()));
            _fileDialog.SaveFileDialog("Export Stripher consent policy", $"Stripher consent policy{{{PolicyShare.FileExtension}}}", name,
                PolicyShare.FileExtension, (ok, path) =>
                {
                    if (!ok)
                        return;

                    try
                    {
                        File.WriteAllText(path, code + Environment.NewLine);
                        Notify($"Exported the policy \"{shown}\" to {path}.", NotificationType.Success);
                    }
                    catch (Exception ex)
                    {
                        Notify($"Could not write {path}: {ex.Message}", NotificationType.Error);
                    }
                });
        }

        ImGui.Separator();
        if (ImGui.Selectable("Import from clipboard"))
            changed |= ImportPolicy(ImGui.GetClipboardText(), ref selected);

        if (ImGui.Selectable("Import from file..."))
            _fileDialog.OpenFileDialog("Import Stripher consent policy", $"Stripher consent policy{{{PolicyShare.FileExtension}}},.*", (ok, path) =>
            {
                if (!ok)
                    return;

                try
                {
                    _pendingPolicyImport = File.ReadAllText(path);
                }
                catch (Exception ex)
                {
                    Notify($"Could not read {path}: {ex.Message}", NotificationType.Error);
                }
            });

        ImGui.Separator();
        ImGui.Checkbox("Convert Local Times to my Time Zone", ref _policyConvertTimes);
        Tooltip("On: rules on local time cover the same moments as for the person who shared the policy, moved into your time zone\n"
          + "(for example 20:00-23:00 in UTC+1 becomes 19:00-22:00 in UTC). A window that moves past midnight moves its days too.\n"
          + "Off: the times stay exactly as written. Eorzea time is the same for everyone and never changes.");

        ImGui.EndPopup();
        return changed;
    }

    private bool ImportPolicy(string text, ref ConsentPolicy selected)
    {
        PolicyShare.PolicyPayload payload;
        try
        {
            payload = PolicyShare.Import(text);
        }
        catch (FormatException ex)
        {
            Notify(ex.Message, NotificationType.Error);
            return false;
        }

        var shift = _policyConvertTimes ? PolicyShare.LocalOffsetMinutes() - payload.UtcOffsetMinutes : 0;
        var added = new List<string>();
        foreach (var p in payload.Policies)
        {
            // Always a new policy: an import never replaces one of yours.
            var copy = p.Clone(UniquePolicyName(p.Name));
            PolicyShare.ShiftLocalTimes(copy, shift);
            copy.Normalize();
            _config.ConsentPolicies.Add(copy);
            added.Add(copy.Name);
            selected          = copy;
            _selectedPolicyId = copy.Id;
        }

        var moved = shift != 0 && payload.Policies.Any(p => p.Rules.Any(r => r.Clock == ConsentClock.LocalTime))
            ? $" Local times moved by {(shift > 0 ? "+" : "-")}{Math.Abs(shift) / 60}:{Math.Abs(shift) % 60:00} to your time zone."
            : string.Empty;
        Notify($"Imported the policy {string.Join(", ", added.Select(n => $"\"{n}\""))}"
          + $"{(payload.MadeWith is { } v ? $" (made with Stripher {v})" : string.Empty)}.{moved}", NotificationType.Success);
        return true;
    }

    /// <summary> The policies a template's own thresholds point at (the Default policy is left out: everyone has one). </summary>
    private IEnumerable<ConsentPolicy> PoliciesUsedBy(StripTemplate t)
    {
        var ids = new HashSet<Guid>();
        if (!t.UseDefaultThreshold)
            ids.Add(t.DamageConsent.PolicyId);
        if (!t.UseDefaultEmoteThresholds)
        {
            ids.Add(t.EmoteThresholds.Consent.PolicyId);
            ids.UnionWith(t.EmoteThresholds.Entries.Select(e => e.PolicyId));
        }

        if (!t.UseDefaultGilThresholds)
        {
            ids.Add(t.GilThresholds.Consent.PolicyId);
            ids.UnionWith(t.GilThresholds.Entries.Select(e => e.PolicyId));
        }

        if (!t.UseDefaultGambling)
        {
            ids.Add(t.Gambling.RollConsent.PolicyId);
            ids.UnionWith(t.Gambling.Rules.Select(r => r.PolicyId));
        }
        ids.Remove(ConsentPolicy.DefaultId);
        return _config.ConsentPolicies.Where(p => ids.Contains(p.Id));
    }

    private string ExportCode(StripTemplate t)
        => TemplateShare.Export(t, _shareIncludePolicies ? PoliciesUsedBy(t).Select(p => p.ForSharing()) : [], VersionText());

    private bool ImportTemplate(string text, ref StripTemplate selected)
    {
        TemplateShare.SharePayload payload;
        try
        {
            payload = TemplateShare.Import(text);
        }
        catch (FormatException ex)
        {
            Notify(ex.Message, NotificationType.Error);
            return false;
        }

        var t = payload.Template!;

        // Policies (only with "Include Consent Policy" ticked): each is added as a new policy, numbered if the name is taken, so an
        // import never replaces or changes one of yours. Anything not brought in this way uses Default.
        var map = new Dictionary<Guid, Guid> { [ConsentPolicy.DefaultId] = ConsentPolicy.DefaultId };
        var added = new List<string>();
        foreach (var p in _shareIncludePolicies ? payload.Policies : [])
        {
            // Named players never come in through a code, even one made by hand.
            foreach (var r in p.Rules)
            {
                r.Names.Clear();
                r.Who &= ~ConsentWho.Named;
            }

            p.Rules.RemoveAll(r => r.Who == ConsentWho.None);
            p.Normalize();
            var copy = p.Clone(UniquePolicyName(p.Name));
            _config.ConsentPolicies.Add(copy);
            map[p.Id] = copy.Id;
            added.Add(copy.Name);
        }

        Guid Map(Guid id)
            => map.TryGetValue(id, out var m) ? m : ConsentPolicy.DefaultId;

        t.DamageConsent.PolicyId              = Map(t.DamageConsent.PolicyId);
        t.EmoteThresholds.Consent.PolicyId    = Map(t.EmoteThresholds.Consent.PolicyId);
        t.GilThresholds.Consent.PolicyId      = Map(t.GilThresholds.Consent.PolicyId);
        t.Gambling.RollConsent.PolicyId       = Map(t.Gambling.RollConsent.PolicyId);
        foreach (var e in t.EmoteThresholds.Entries)
            e.PolicyId = Map(e.PolicyId);
        foreach (var g in t.GilThresholds.Entries)
            g.PolicyId = Map(g.PolicyId);
        foreach (var r in t.Gambling.Rules)
            r.PolicyId = Map(r.PolicyId);

        t.Name = UniqueName(t.Name);
        // Right under the selected template, in its folder, so no folder is split.
        var index = _config.Templates.IndexOf(selected);
        if (index >= 0)
            t.Folder = selected.Folder;
        _config.Templates.Insert(index < 0 ? _config.Templates.Count : index + 1, t);
        _selectedTemplateId = t.Id;
        selected            = t;
        Notify($"Imported \"{t.Name}\"{(payload.MadeWith is { } v ? $" (made with Stripher {v})" : string.Empty)}."
          + (added.Count > 0 ? $" Added consent policies: {string.Join(", ", added)}." : string.Empty)
          + (!_shareIncludePolicies && payload.Policies.Count > 0
                ? $" The code also has {payload.Policies.Count} consent polic{(payload.Policies.Count == 1 ? "y" : "ies")}, left out: tick \"Include Consent Policy\" to bring them in."
                : string.Empty)
          + " Double-click it in the list to use it.", NotificationType.Success);
        return true;
    }

    private string UniquePolicyName(string baseName)
    {
        var name = baseName;
        for (var n = 2; _config.ConsentPolicies.Any(p => p.Name == name); ++n)
            name = $"{baseName} {n}";
        return name;
    }

    private static void Notify(string text, NotificationType type)
        => Plugin.Notifications.AddNotification(new Notification
        {
            Title   = "Stripher",
            Content = text,
            Type    = type,
        });
}
