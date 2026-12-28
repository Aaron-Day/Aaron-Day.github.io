using AngleSharp.Dom;
using Bunit;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The games form's markup: the label, the control, the hint, the notice and the error, and the shapes the
/// accessibility ruling of 2026-12-28 prescribes for each.
/// </summary>
/// <remarks>
/// Rendered on its own rather than through the page, because the form injects nothing and the page's own
/// states are a separate class. The rules that are about the FORM and not about one field use
/// <see cref="MarkupRules"/>, the same scanner the public pages and the record editor answer to: the editor
/// is exempt from nothing, and this form is the first in the project that builds a full described-by chain
/// rather than giving one up.
/// </remarks>
public sealed class GameFormTests
{
    private static GameRecord Game(string name, string handle, string[]? mechanics = null) =>
        new(name, handle, "", null, null, null, [], null, null, null, null, null, null, null,
            mechanics ?? [], [], null, null);

    private static readonly GameRecord[] Collection =
    [
        Game("Wingspan", "wingspan", ["Card Drafting"]),
        Game("Azul", "azul"),
        Game("clank in space", "clank-in-space"),
    ];

    private static IReadOnlySet<string> Held() =>
        new HashSet<string>(Collection.Select(g => g.Handle), StringComparer.Ordinal);

    private static IRenderedComponent<GameForm> Render(
        BunitContext context, GameDraft draft, bool apiSupported = true, string? folder = "MovieLibrary",
        string outcome = "") =>
        context.Render<GameForm>(p => p
            .Add(f => f.Draft, draft)
            .Add(f => f.Collection, Collection)
            .Add(f => f.Held, Held())
            .Add(f => f.ApiSupported, apiSupported)
            .Add(f => f.FolderName, folder)
            .Add(f => f.Outcome, outcome));

    private static IElement Root(IRenderedComponent<GameForm> cut) => MarkupRules.Parse(cut.Markup);

    // ---- Naming ----

    [Fact]
    public void EveryControlHasANativeLabelForItAndNoTwoControlsShareAName()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        var controls = cut.FindAll("input, textarea, select").ToList();

        // T1: eighteen fields, and a rule that found fewer is checking fewer. Fourteen single-line boxes,
        // three text areas and one select.
        Assert.Equal(18, controls.Count);

        foreach (var control in controls)
        {
            var id = control.GetAttribute("id");
            Assert.False(string.IsNullOrEmpty(id), "A control with no id cannot be reached by a label's for.");

            var labels = cut.FindAll($"label[for=\"{id}\"]").ToList();
            Assert.Single(labels);
            Assert.False(string.IsNullOrWhiteSpace(labels[0].TextContent),
                $"The label for {id} is empty, so the control announces as its role alone.");
        }

        // A29: two controls with one name leave a reader unable to tell which box they are standing in.
        var names = controls
            .Select(c => cut.Find($"label[for=\"{c.GetAttribute("id")}\"]").TextContent.Trim())
            .ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryInteractiveElementInTheFormHasAnAccessibleNameAndEveryIdReferenceResolves()
    {
        using var context = new BunitContext();
        var root = Root(Render(context, new GameDraft()));

        // T1: the scanner reached the markup. Eighteen controls and two buttons.
        Assert.True(MarkupRules.InteractiveElements(root).Count >= 20,
            "The interactive scan found " + MarkupRules.InteractiveElements(root).Count
            + " elements; there are at least twenty.");
        Assert.True(MarkupRules.IdReferences(root).Count >= 18,
            "The reference scan found " + MarkupRules.IdReferences(root).Count
            + " references; every field with a hint contributes one.");

        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Empty(MarkupRules.EveryAriaAttributeIsARealOne(root));
        Assert.Empty(MarkupRules.EveryRoleIsARealRole(root));
        Assert.Empty(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(root));
        Assert.Empty(MarkupRules.NoElementHasAPositiveTabIndex(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
    }

    // ---- The described-by chain, which this form BUILDS rather than inherits ----

    [Fact]
    public void EveryHintIsRenderedInItsOwnFieldsContainerAndIsNamedByThatFieldsBox()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        var hinted = 0;

        foreach (var control in cut.FindAll("input, textarea, select"))
        {
            var id = control.GetAttribute("id")!;
            var hint = cut.FindAll($"p#{id}-hint").SingleOrDefault();

            if (hint is null) continue;

            hinted++;

            // In the FIELD'S OWN container, not in a block at the foot of the form.
            Assert.Equal(control.ParentElement, hint.ParentElement);

            var described = control.GetAttribute("aria-describedby") ?? "";
            Assert.Contains($"{id}-hint", described.Split(' '), StringComparer.Ordinal);
        }

        // Seventeen of the eighteen. The name has none: its label says everything the field has to say, and
        // a hint that restates a label is a sentence a reader hears on every focus for nothing.
        Assert.Equal(17, hinted);
        Assert.Empty(cut.FindAll("p.game-hint:empty"));
    }

    [Fact]
    public void AnErrorAppearsAfterTheHintAndJoinsTheDescribedByListOnlyOnceItIsRendered()
    {
        using var context = new BunitContext();
        var draft = new GameDraft { Name = "Azul", Handle = "", MinPlayers = "2", MaxPlayers = "4" };
        var cut = Render(context, draft);

        var before = cut.Find("input#game-handle");
        Assert.Null(before.GetAttribute("aria-invalid"));
        Assert.DoesNotContain("game-handle-error", before.GetAttribute("aria-describedby") ?? "", StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#game-handle-error"));

        // On blur, which is the first moment the value is finished. Never per keystroke.
        before.Blur();

        var after = cut.Find("input#game-handle");
        Assert.Equal("true", after.GetAttribute("aria-invalid"));

        var described = (after.GetAttribute("aria-describedby") ?? "").Split(' ');
        // THE HINT FIRST AND THE ERROR LAST: the hint is the field's permanent description and the error is
        // a visitor, so the order is the order the paragraphs are rendered in.
        Assert.Equal(["game-handle-hint", "game-handle-error"], described);

        var container = cut.Find("input#game-handle").ParentElement!;
        var paragraphs = container.QuerySelectorAll("p").Select(p => p.ClassName).ToList();
        Assert.Equal(["game-hint", "game-error"], paragraphs);
    }

    [Fact]
    public void NoFieldRendersAStateSentence()
    {
        // THE RISK THE RULING NAMES BY NAME: an implementer reading RecordForm and inventing a state
        // sentence for a field that has no upstream value to be in a state about. The record form's eight
        // fields each carry one because each corrects a TMDB value and a reader has to be told which of
        // three states the field is in; a board game has no upstream anything. The model is that form's
        // FRANCHISE field, the one with no paragraph beside it, and this is eighteen of them.
        using var context = new BunitContext();
        var draft = new GameDraft { Name = "Azul", Handle = "", MinPlayers = "2", MaxPlayers = "4" };
        var cut = Render(context, draft);
        cut.Find("input#game-handle").Blur();

        var allowed = new[] { "game-hint", "game-notice", "game-error" };

        foreach (var field in cut.FindAll("div.game-field"))
        {
            foreach (var paragraph in field.QuerySelectorAll("p"))
            {
                Assert.True(allowed.Contains(paragraph.ClassName, StringComparer.Ordinal),
                    "A paragraph in a field's own container that is not a hint, a notice or an error is a "
                    + "state sentence, and a field with no upstream value has no state to be in. It reads: "
                    + paragraph.TextContent);
            }
        }

        // T1: the loop had fields with paragraphs in them, so it did not pass over nothing.
        Assert.Equal(18, cut.FindAll("div.game-field").Count);
        Assert.True(cut.FindAll("div.game-field p").Count >= 18);
    }

    [Fact]
    public void BothPlayerBoxesDescribeTheOneDerivedSentenceAndItIsNoLiveRegion()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft { Name = "Azul", Handle = "x", MinPlayers = "2", MaxPlayers = "4" });

        foreach (var id in new[] { "game-min-players", "game-max-players" })
        {
            var described = (cut.Find($"input#{id}").GetAttribute("aria-describedby") ?? "").Split(' ');
            Assert.Equal([$"{id}-hint", "game-player-counts"], described);
        }

        var sentence = cut.Find("p#game-player-counts");
        Assert.Contains("2 to 4", sentence.TextContent, StringComparison.Ordinal);
        Assert.Null(sentence.GetAttribute("aria-live"));
        Assert.Null(sentence.GetAttribute("role"));

        // It is a sentence under the pair and not a third cell beside them.
        Assert.Equal("FIELDSET", sentence.ParentElement!.TagName);
    }

    // ---- The controls the ruling chose, and the ones it refused ----

    [Fact]
    public void NothingTurnsOnNativeConstraintValidationAndNoBoxIsASpinButton()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        foreach (var control in cut.FindAll("input, textarea, select"))
        {
            // Each of these is a second error channel with a bubble of its own and no described-by link.
            // THE VALIDATION IS IN C#.
            foreach (var attribute in new[] { "pattern", "min", "max", "step", "maxlength", "required" })
                Assert.False(control.HasAttribute(attribute),
                    $"{control.GetAttribute("id")} carries {attribute}, which turns on native constraint "
                    + "validation: a second error channel with no described-by link of its own.");

            Assert.Equal("off", control.GetAttribute("autocomplete"));

            // Nothing is made inert: readonly never disabled, and never a bare aria-disabled on a text box.
            Assert.False(control.HasAttribute("disabled"));
            Assert.Null(control.GetAttribute("aria-disabled"));
        }

        // A spin button's arrows are under the target floor and adjacent to each other, the scroll wheel
        // changes the value with nothing said, and it announces as "spin button".
        Assert.Empty(cut.FindAll("input[type=\"number\"]"));
        Assert.Empty(cut.FindAll("input[type=\"range\"]"));
        Assert.All(cut.FindAll("input"), i => Assert.Equal("text", i.GetAttribute("type")));
    }

    [Fact]
    public void TheMechanicsAndCategoriesAreTextAreasAndNeitherIsAClosedListOfAnyKind()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        foreach (var id in new[] { "game-mechanics", "game-categories" })
        {
            var box = cut.Find($"textarea#{id}");
            Assert.Contains("one", box.ParentElement!.QuerySelector("p.game-hint")!.TextContent,
                StringComparison.OrdinalIgnoreCase);
        }

        // REFUSED BY THE RULING, each for a measured reason: a combobox would be this project's first custom
        // ARIA widget and would need a result count, which is a live region; a datalist cannot attach to a
        // text area at all; a closed list of any kind cannot accept a value the collection has never seen,
        // which is the one thing these two fields exist to be able to do.
        Assert.Empty(cut.FindAll("datalist"));
        Assert.Empty(cut.FindAll("select[multiple]"));
        Assert.Empty(cut.FindAll("[role=\"combobox\"]"));
        Assert.Equal(3, cut.FindAll("textarea").Count);
    }

    [Fact]
    public void TheBaseGameIsANativeSelectWhoseFirstOptionIsASentenceAndNeverAnEmptyOne()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        var select = cut.Find("select#game-expands");
        var options = select.QuerySelectorAll("option").ToList();

        // 231 of the 308 records are not expansions, so this is the ordinary answer and has to read as one
        // rather than as a gap in the list.
        Assert.Equal("", options[0].GetAttribute("value"));
        Assert.Equal(GameDraft.NotAnExpansion, options[0].TextContent);
        Assert.DoesNotContain(options.Skip(1), o => string.IsNullOrEmpty(o.TextContent.Trim()));

        // Ordered by name, case ignored, and labelled so two games with one name are still told apart. The
        // name comes first because native type-ahead matches a PREFIX: typing "clank" has to arrive.
        Assert.Equal(
            ["Azul (azul)", "clank in space (clank-in-space)", "Wingspan (wingspan)"],
            options.Skip(1).Select(o => o.TextContent));
        Assert.Equal(["azul", "clank-in-space", "wingspan"], options.Skip(1).Select(o => o.GetAttribute("value")));
    }

    [Fact]
    public void TheRecordBeingAuthoredIsNeverAmongItsOwnBaseGameOptions()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft { Handle = "azul" });

        var values = cut.FindAll("select#game-expands option").Select(o => o.GetAttribute("value")).ToList();

        Assert.DoesNotContain("azul", values);
        Assert.Contains("wingspan", values);
    }

    [Fact]
    public void ADisagreementBetweenTheBaseGameAndTheCategoryIsStatedBesideTheBaseGame()
    {
        using var context = new BunitContext();
        var draft = new GameDraft
        {
            Name = "Wingspan: European Expansion",
            Handle = "wingspan-european-expansion",
            ExpandsHandle = "wingspan",
            Categories = "Card Game",
        };
        var cut = Render(context, draft);

        Assert.Empty(cut.FindAll("#game-expands-notice"));

        cut.Find("select#game-expands").Blur();

        var notice = cut.Find("p#game-expands-notice");
        Assert.Contains("Wingspan", notice.TextContent, StringComparison.Ordinal);
        Assert.Contains("changes neither", notice.TextContent, StringComparison.Ordinal);

        // A NOTICE AND NOT AN ERROR: the box is not marked wrong and the save is not blocked.
        Assert.Null(cut.Find("select#game-expands").GetAttribute("aria-invalid"));
        Assert.Contains("game-expands-notice",
            (cut.Find("select#game-expands").GetAttribute("aria-describedby") ?? "").Split(' '),
            StringComparer.Ordinal);
    }

    // ---- The form as a whole ----

    [Fact]
    public void TheFormDeclaresNoFormElementAndEveryButtonIsTypeButton()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        // A bare form with no submit handler turns Enter into a native GET that reloads the whole
        // WebAssembly app and loses every unsaved edit.
        Assert.Empty(cut.FindAll("form"));

        var buttons = cut.FindAll("button").ToList();
        Assert.Equal(2, buttons.Count);
        Assert.All(buttons, b => Assert.Equal("button", b.GetAttribute("type")));
    }

    [Fact]
    public void TheSaveControlSaysItIsUnavailableWithAriaDisabledAndNeverWithTheAttribute()
    {
        using var context = new BunitContext();

        var granted = Render(context, new GameDraft());
        Assert.Null(granted.Find("button.game-save").GetAttribute("aria-disabled"));
        Assert.False(granted.Find("button.game-save").HasAttribute("disabled"));

        using var ungranted = new BunitContext();
        var waiting = Render(ungranted, new GameDraft(), folder: null);

        // Disabling the focused element blurs it and drops focus to the body. The click still arrives and is
        // ignored in code.
        Assert.Equal("true", waiting.Find("button.game-save").GetAttribute("aria-disabled"));
        Assert.False(waiting.Find("button.game-save").HasAttribute("disabled"));
        Assert.Contains("No folder chosen yet", waiting.Find("p.game-grant").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ABrowserWithNoFolderApiIsOfferedNoSaveAtAllAndIsToldWhyAndWhatToDo()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft(), apiSupported: false);

        // A control that cannot do the thing its name says is worse than no control, and there is no
        // download route here: a file arriving in the downloads folder would have to be moved over the real
        // one by hand, with no copy kept.
        Assert.Empty(cut.FindAll("button"));
        Assert.Equal(GameForm.NoApiSentence, cut.Find("p.game-grant").TextContent);
        Assert.Contains("Chrome or Edge", cut.Find("p.game-grant").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOutcomeContainerIsRenderedInEveryStateAndCanTakeFocus()
    {
        using var context = new BunitContext();

        var empty = Render(context, new GameDraft());
        var quiet = empty.Find("p.game-outcome");
        Assert.Equal("-1", quiet.GetAttribute("tabindex"));
        Assert.Equal("", quiet.TextContent);

        // No live-region attribute and no status or alert role: a focused container's own text IS the
        // statement, and the page's assertive arm is raised only where the move did not happen.
        Assert.Null(quiet.GetAttribute("aria-live"));
        Assert.Null(quiet.GetAttribute("role"));

        using var said = new BunitContext();
        var reported = Render(said, new GameDraft(), outcome: "It worked.");
        Assert.Equal("It worked.", reported.Find("p.game-outcome").TextContent);
        Assert.Equal("-1", reported.Find("p.game-outcome").GetAttribute("tabindex"));
    }

    [Fact]
    public void TheGroupsAreNamedFieldsetsAndTheGridIsOnAWrapperInsideEachOneAndNotOnTheFieldset()
    {
        using var context = new BunitContext();
        var cut = Render(context, new GameDraft());

        var fieldsets = cut.FindAll("fieldset").ToList();
        Assert.Equal(GameDraft.Groups.Count, fieldsets.Count);
        Assert.Equal(GameDraft.Groups, fieldsets.Select(f => f.QuerySelector("legend")!.TextContent).ToList());

        foreach (var fieldset in fieldsets)
        {
            var grid = fieldset.QuerySelectorAll(":scope > div.game-fields").ToList();
            Assert.Single(grid);
            Assert.False(fieldset.ClassList.Contains("game-fields"));
            Assert.True(grid[0].QuerySelectorAll("div.game-field").Length > 1,
                "A group of one field is not a group, so no fieldset here may hold a single control.");
        }

        // The two that are rendered on their own, for exactly that reason.
        Assert.Equal(2, cut.FindAll("div.game-form > div.game-field").Count);
    }

    // ---- One form, two modes ----

    [Fact]
    public void CorrectingARecordRendersTheSameEighteenFieldsAndChangesOnlyTheSaveControlsName()
    {
        // THE RULING THIS FORM IS BUILT ON: one form, two modes, and no fork into an add-form and an
        // edit-form. Two copies of eighteen fields are two places for a hint, a refusal or a described-by
        // chain to drift apart, and the drift would show on whichever of the two the owner uses less. The
        // comparison is the markup of both modes with the one difference taken out.
        using var adding = new BunitContext();
        using var correcting = new BunitContext();

        var record = Collection[1];
        var blank = Render(adding, new GameDraft());
        var loaded = Render(correcting, GameDraft.For(record));

        Assert.Equal(18, loaded.FindAll("div.game-field").Count);
        Assert.Equal(
            blank.FindAll("input, textarea, select").Select(c => c.GetAttribute("id")),
            loaded.FindAll("input, textarea, select").Select(c => c.GetAttribute("id")));
        Assert.Equal(
            blank.FindAll("input, textarea, select").Select(c => c.GetAttribute("aria-describedby")),
            loaded.FindAll("input, textarea, select").Select(c => c.GetAttribute("aria-describedby")));
        Assert.Equal(
            blank.FindAll("p").Select(p => p.ClassName),
            loaded.FindAll("p").Select(p => p.ClassName));

        // The one control whose name may not be shared: a press in this mode writes over a record that
        // already exists and adds nothing, so a button still reading "Add this game to the library" would be
        // telling the owner the file is about to gain a record when it is not.
        Assert.Equal(GameForm.SaveName, blank.Find("button.game-save").TextContent.Trim());
        Assert.Equal(
            GameForm.SaveCorrectionName(record.Name), loaded.Find("button.game-save").TextContent.Trim());
        Assert.Contains(record.Name, GameForm.SaveCorrectionName(record.Name), StringComparison.Ordinal);
    }

    [Fact]
    public void TheBaseGameListDropsTheRecordBeingCorrectedAndOffersEveryOtherOne()
    {
        using var context = new BunitContext();
        var record = Collection[1];
        var cut = Render(context, GameDraft.For(record));

        var offered = cut.FindAll("select#game-expands option")
            .Select(o => o.GetAttribute("value")).Where(v => v is { Length: > 0 }).ToList();

        // A game cannot expand itself, and every other record in the collection is still a candidate.
        Assert.DoesNotContain(record.Handle, offered);
        Assert.Equal(Collection.Length - 1, offered.Count);
    }

    // ---- The stylesheet, which no rendered test can see ----

    [Fact]
    public void TheFormsSheetReadsTheTargetTokenAndNeverFadesAnythingOut()
    {
        var css = File.ReadAllText(WebRoot.EditorFiles("GameForm.razor.css").Single());
        var declarations = WebRoot.WithoutCssComments(css);

        Assert.Matches(@"min-height\s*:\s*var\(--touch\)", declarations);

        // opacity turns axe's colour-contrast check INCOMPLETE, which is a scan that stops answering rather
        // than a scan that passes, and a muted class is the same thing by another name.
        Assert.DoesNotContain("opacity", declarations, StringComparison.Ordinal);

        // A control's sole boundary is drawn in the strong token: --line is 1.37:1 against the background
        // and fails SC 1.4.11, which axe has no rule for at any tag.
        Assert.Matches(@"border\s*:\s*2px solid var\(--line-strong\)", declarations);

        // No second copy of the global hidden rule, and nothing pinned to the viewport or animated.
        Assert.DoesNotContain("visually-hidden", declarations, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\d(vh|dvh|svh|lvh|vw)\b", declarations);
        Assert.DoesNotMatch(@"(transition|animation)\s*:", declarations);
    }

    [Fact]
    public void ThePagesOwnSheetReDeclaresTheEditorsTargetTokenBecauseAScopedSheetCannotReachThisPage()
    {
        // Blazor compiles a component sheet's selectors with the attribute of the component that wrote the
        // markup, so RecordEditor.razor.css's declaration matches nothing here however the wrapper is named.
        // Without this rule the form would inherit app.css's :root value, which is the published site's.
        var css = File.ReadAllText(WebRoot.EditorFiles("GameEditor.razor.css").Single());

        Assert.Matches(@"\.editor-scope\s*\{[^}]*--touch\s*:\s*24px", WebRoot.WithoutCssComments(css));

        // The figure the editor gave up may not be written in an editor sheet at all, in a declaration or in
        // a comment: WorklistTests concatenates every one of them and forbids the literal.
        Assert.DoesNotContain("44px", css, StringComparison.Ordinal);
    }
}
