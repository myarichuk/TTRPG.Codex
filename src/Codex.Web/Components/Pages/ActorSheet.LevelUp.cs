using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;

namespace Codex.Web.Components.Pages;

/// <summary>Level up: the plan for the next level, the picks made for it, taking it, and the AI's advice.</summary>
public partial class ActorSheet
{
    private async Task SuggestLevelUpAsync()
    {
        if (actor == null || campaign == null || currentUserId == null || busy != null) return;
        busy = "level";
        var ct = aiCall.Begin();
        try
        {
            var snapshot = ApplyEdits(new ActorDocument { Id = actor.Id, CampaignId = actor.CampaignId, Kind = actor.Kind, OwnerUserId = actor.OwnerUserId, Name = actor.Name });
            levelUpAdvice = await Ai.LevelUpAsync(ForAi(snapshot), campaign, system, currentUserId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            flash = Flash.Info(L["Common.Ai.Stopped"]);
        }
        catch (AiNotConfiguredException)
        {
            flash = Flash.Error(L["Actor.Sheet.NoAiProvider"]);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "AI level-up failed for actor {ActorId}", ActorId);
            flash = Flash.Error(L["Actor.Sheet.AiSuggestFailed", AiFailureText.For(L, ex)]);
        }
        finally
        {
            aiCall.End(ct);
            busy = null;
        }
    }

    // ---- Level up (U4): what the next level brings, from a copy of the sheet at that level, before it is taken. ----

    private LevelUpPlan? levelUpPlan;
    private LevelUpPlan? levelUpDone;
    private int? levelUpRoll;

    // The picks made in the stepper for the choices the level opens, by choice key. The plan is worked out on a copy of the sheet, so they
    // are laid on each copy and written to the sheet only when the level is taken.
    private readonly Dictionary<string, IReadOnlyList<string>> levelUpPicks = new(StringComparer.Ordinal);

    private void PickForLevelUp(ChoiceEdit edit)
    {
        levelUpPicks[edit.Key] = edit.Picks;
        PlanLevelUp();
    }

    private const string LevelUpFragment = "level-up";
    private string? levelUpAddress;

    /// <summary>The note that the GM granted a level links to the sheet with the next level open (<c>#level-up</c>).</summary>
    private void OpenLevelUpFromAddress()
    {
        if (levelUpAddress == Nav.Uri || evaluation == null || Nav.ToAbsoluteUri(Nav.Uri).Fragment.TrimStart('#') != LevelUpFragment) return;
        levelUpAddress = Nav.Uri;
        if (!CanEdit || !HasLevel || AtMaxLevel) return;
        if (!Layout.Any(s => s.Widgets.Any(w => Is(w, "level-up")))) return;
        OpenTabWith(w => Is(w, "level-up"), ActiveTab);
        OpenLevelUp();
        pendingRule = LevelUpFragment;
        StateHasChanged();
    }

    private void OpenLevelUp()
    {
        levelUpDone = null;
        levelUpRoll = null;
        levelUpPicks.Clear();
        levelUpClassId = evaluation?.Classes.FirstOrDefault(c => c.IsFirst)?.Id ?? "";
        PlanLevelUp();
    }

    private void CloseLevelUp()
    {
        levelUpPlan = null;
        levelUpRoll = null;
        levelUpPicks.Clear();
    }

    private void ChooseLevelUpClass(string? classId)
    {
        levelUpClassId = classId ?? "";
        levelUpPicks.Clear(); // another class opens other choices
        PlanLevelUp();
    }

    /// <summary>Works out the next level on a copy: the sheet itself changes only when the level is taken.</summary>
    private void PlanLevelUp()
    {
        if (engine == null || evaluation == null || Rules == null || AtMaxLevel)
        {
            levelUpPlan = null;
            return;
        }

        // A copy to work the next level out on, never saved; from the live view at a table so it is compared with `evaluation` on equal terms.
        var sheet = new Dictionary<string, object>(RulesSheet());
        RaiseLevel(sheet);
        foreach (var (key, picks) in levelUpPicks) SheetRuleEngine.SetChoice(sheet, key, picks);
        engine.ApplyInherited(sheet);
        engine.ApplyAttributeTotals(sheet);
        var after = engine.Evaluate(sheet, linkedSheets);
        var level = YamlValues.GetInt(sheet, LevelField!) ?? CurrentLevel + 1;

        ContentEntry? cls;
        ContentEntry? subclass;
        int classLevel;
        if (after.Classes.Count > 0)
        {
            var gaining = after.Classes.FirstOrDefault(c => c.Id == levelUpClassId) ?? after.Classes.First(c => c.IsFirst);
            (cls, subclass, classLevel) = (gaining.Entry, gaining.Subclass, gaining.Level);
        }
        else
        {
            // Without class levels the character level is the class's.
            var classField = Rules.Multiclass?.ClassField ?? system?.FieldRoles.Class;
            var type = system?.ActorFields.FirstOrDefault(f => f.Key == classField)?.TargetEntityType ?? classField;
            cls = classField != null && type != null && YamlValues.GetString(sheet, classField) is { Length: > 0 } classId ? ContentRegistry.GetEntry(campaign!.SystemId, type, classId) : null;
            subclass = null;
            classLevel = level;
        }

        levelUpPlan = LevelUpPlan.Build(Rules, evaluation, after, level,
            cls == null ? null : ContentRegistry.Localize(cls, L.Culture.Name), classLevel,
            subclass == null ? null : ContentRegistry.Localize(subclass, L.Culture.Name),
            Rules.Skills?.BonusKey ?? Rules.Spellcasting?.BonusKey);
    }

    /// <summary>The level on <paramref name="sheet"/> one higher: the character level, and the class gaining it when it is not the
    /// first (the first class gets whatever the others don't take, so only another class is written down). A rolled hit die
    /// goes with it.</summary>
    private void RaiseLevel(Dictionary<string, object> sheet)
    {
        var level = (YamlValues.GetInt(sheet, LevelField!) ?? 1) + 1;
        sheet[LevelField!] = (long)level;
        if (Rules?.Multiclass is { } multiclass && evaluation?.Classes.FirstOrDefault(c => c.IsFirst) is { } first
            && !string.IsNullOrEmpty(levelUpClassId) && levelUpClassId != first.Id)
        {
            var classes = SheetRuleEngine.ParseClassLevels(sheet, multiclass.Key);
            var index = classes.FindIndex(c => c.Id == levelUpClassId);
            if (index >= 0) classes[index] = classes[index] with { Level = classes[index].Level + 1 };
            else classes.Add(new OtherClass(levelUpClassId, 1));
            sheet[multiclass.Key] = classes.Select(SheetRuleEngine.FormatClassLevel).Cast<object>().ToList();
        }

        if (levelUpRoll is { } roll && Rules?.HitPoints is { } hp)
        {
            var rolls = SheetRuleEngine.RawList(sheet, hp.RollsKey);
            while (rolls.Count < level - 1) rolls.Add("0");
            rolls[level - 2] = roll.ToString(System.Globalization.CultureInfo.InvariantCulture);
            sheet[hp.RollsKey] = rolls.Cast<object>().ToList();
        }
    }

    private void SetLevelUpRoll(int? roll)
    {
        levelUpRoll = roll;
        PlanLevelUp();
    }

    private void RollLevelUpHitDie(int die)
    {
        levelUpRoll = RuntimeManager.DiceRollerFor(campaign?.SystemId ?? string.Empty).Roll($"1d{die}").Total;
        PlanLevelUp();
    }

    private void ApplyLevelUp()
    {
        if (AtMaxLevel || levelUpPlan is not { } taken) return;
        RaiseLevel(editSheet);
        // A choice left open is not written: it stays pending on the sheet, to make later.
        foreach (var (key, picks) in levelUpPicks)
        {
            if (engine != null) engine.ChangeChoice(editSheet, key, picks, linkedSheets);
            else SheetRuleEngine.SetChoice(editSheet, key, picks);
        }

        levelUpPicks.Clear();
        levelUpPlan = null;
        Reevaluate();
        levelUpDone = taken;
        levelUpRoll = null;
        levelUpClassId = evaluation?.Classes.FirstOrDefault(c => c.IsFirst)?.Id ?? "";
        flash = Flash.Info(L["Actor.Sheet.LevelSet", CurrentLevel]);
    }

    private void AppendAdviceToNotes()
    {
        if (levelUpAdvice == null) return;
        var key = schema?.Fields.FirstOrDefault(f => f.Type == FieldType.LongText)?.Key ?? "notes";
        var existing = YamlValues.GetString(editSheet, key) ?? string.Empty;
        editSheet[key] = (existing.TrimEnd() + "\n\n" + L["Actor.Sheet.LevelPlan", CurrentLevel + 1] + "\n" + levelUpAdvice).Trim();
        levelUpAdvice = null;
        flash = Flash.Info(L["Actor.Sheet.AddedNotes"]);
    }
}
