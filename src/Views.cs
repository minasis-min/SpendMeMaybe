using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using MinasisUI;
using MinasisUI.Workspace;
using Dalamud.Interface.Windowing;
using CommandRole = SoftCharcoalFlowUiKit.CommandRole;

namespace SpendMeMaybe;

public sealed class Views : IDisposable
{
    private const float RegisteredColumnsBreakpoint = 600;
    private static WorkspaceDefinition Definition => new("SpendMeMaybe.Settings", PluginText.Get("SpendMeMaybeSettings"), "Spend Me\nMaybe",
        $"Ver {typeof(Views).Assembly.GetName().Version?.ToString(3)}",
        [
            Page("registered", PluginText.Get("TrackedItems"), FontAwesomeIcon.Coins),
            Page("add", PluginText.Get("AddItems"), FontAwesomeIcon.Plus),
            new("layout", PluginText.Get("Layout"), FontAwesomeIcon.PaintBrush, [new("placement", PluginText.Get("Placement")), new("size", PluginText.Get("Style"))]),
            new("extras", PluginText.Get("Extras"), FontAwesomeIcon.PuzzlePiece, [new("teleport", PluginText.Get("Teleport")), new("commands", PluginText.Get("Commands"))])
        ]);
    private static WorkspacePage Page(string id, string label, FontAwesomeIcon icon) => new(id, label, icon, []);
    private readonly WorkspaceUi workspace;
    private readonly WorkspaceListState registeredList = new() { AllowReorder = true, CheckboxAfterHandle = true };
    private readonly List<WorkspaceListItem> registeredItems = [];
    private long? pendingUiRevision;
    private readonly WindowSystem windows = new("SpendMeMaybe");
    private readonly WorkspaceWindow window;
    private readonly WorkspaceFonts fonts;
    private readonly IFontHandle axisFont;
    private static readonly Vector2[] OutlineDirections =
    [
        new(-1, 0), new(1, 0), new(0, -1), new(0, 1),
        new(-.7071f, -.7071f), new(.7071f, -.7071f), new(-.7071f, .7071f), new(.7071f, .7071f)
    ];
    private readonly WorkspaceUi[] surfaces;
    private Ui ui => workspace.Controls;
    private MinasisUI.FlowNewGen.FlowSettings form => workspace.SettingsForm;
    private static readonly Settings Defaults = new();
    private readonly ITextureProvider textures;
    private readonly Settings settings;
    private readonly SettingsStore store;
    private readonly ItemCatalog catalog;
    private readonly Action changed;
    private readonly Action positionChanged;
    private readonly Action drawSettings;
    private readonly Action<TrackedItem> submit;
    private readonly CommandScheduler scheduler;
    private readonly Dictionary<Guid, CountReading> readings = [];
    private readonly ClickGesture gesture = new();
    private readonly record struct OverlayRow(TrackedItem Entry, ItemInfo? Info, CountReading Count, string Key, string Name, string Label);
    private readonly List<OverlayRow> overlayRows = [];
    private readonly List<OverlayMeasureRow> measureRows = [];
    private readonly OverlayGeometryCache geometry = new();
    private static readonly Func<string, Vector2> MeasureLabel = static text => ImGui.CalcTextSize(text);
    private bool rowsDirty = true, registeredDirty = true, disposed;
    private SoftCharcoalFlowUiKit.UiChoice[] overlayFontChoices = [], ruleChoices = [], visibilityChoices = [];
    private UiChoice[] directionChoices = [], reclickChoices = [];
    private static readonly UiChoice[] ProviderChoices = [new("teleporter", "Teleporter"), new("lifestream", "Life Stream")];
    private Guid? selected;
    private Guid? commandEditorItem;
    private string commandEditorId = "";
    private CommandInputState commandEditor = new();
    private string search = "";
    private string? checkedCommands;
    private bool commandsValid;
    private string commandError = "";
    private List<ItemInfo> results = [];
    private uint selectedTokenId;
    private bool displayedEnglish;
    private bool languageChanged;
    private UiChoiceGroup[]? tokenGroups;
    private readonly OverlayMoveGesture overlayMove = new();
    public bool ConfigOpen
    {
        get => window.IsOpen;
        set => window.IsOpen = workspace.IsOpen = value;
    }
    public Views(IDalamudPluginInterface pi, ITextureProvider textures, Settings settings, SettingsStore store, ItemCatalog catalog, Action changed, Action<TrackedItem> submit, CommandScheduler scheduler, Action? positionChanged = null)
    {
        this.textures = textures; this.settings = settings; this.store = store; this.catalog = catalog; this.changed = changed; this.submit = submit;
        this.scheduler = scheduler;
        this.positionChanged = positionChanged ?? changed;
        drawSettings = windows.Draw;
        workspace = new(Definition, new WorkspaceState { ExpandedSize = new(900, 630), IsOpen = false },
            new WorkspacePreferences
            {
                SidebarCollapsed = settings.SettingsSidebarCollapsed,
                ColumnWidths = new(settings.SettingsColumnWidths)
            });
        workspace.Persistence.SaveRequested += SaveUiPreferences;
        workspace.SidebarAfterNavigation = () =>
        {
            workspace.Divider();
            DrawLanguage();
        };
        workspace.ContentFooterHeight = width => store.Notice is { Length: > 0 } message
            ? ui.GetSaveFailureFooterHeight(width, message, canRetry: false)
            : 0;
        workspace.ContentFooter = () =>
        {
            if (store.Notice is { Length: > 0 } message)
                ui.SaveStatus("settings-save", UiSavePhase.Failed, message);
        };
        ApplyLanguage();
        try
        {
            fonts = new(pi);
            axisFont = pi.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, 18));
            window = new(workspace, DrawSettingsContent);
            surfaces = [workspace];
            windows.AddWindow(window);
        }
        catch
        {
            workspace.Persistence.SaveRequested -= SaveUiPreferences;
            try { windows.RemoveAllWindows(); }
            finally { UiResourceDisposal.DisposeAll([workspace, fonts, axisFont]); }
            throw;
        }
    }
    private void SaveUiPreferences(WorkspaceSaveRequest request)
    {
        settings.SettingsSidebarCollapsed = request.Preferences.SidebarCollapsed;
        settings.SettingsColumnWidths = new(request.Preferences.ColumnWidths);
        pendingUiRevision = request.Revision;
        store.QueueSave(System.Diagnostics.Stopwatch.GetTimestamp());
        UpdateSaveStatus(false);
    }

    public void UpdateSaveStatus(bool saved)
    {
        if (pendingUiRevision is not { } revision) return;
        if (saved)
        {
            workspace.Persistence.AcknowledgeSaved(revision);
            pendingUiRevision = null;
        }
        else if (store.Notice.Length > 0)
            workspace.Persistence.ReportSaveFailure(revision, store.Notice);
    }
    public void SetReading(TrackedItem item, CountReading reading)
    {
        var id = item.Id;
        if (!readings.TryGetValue(id, out var old) || old != reading)
        {
            if (Rules.Shown(item, old, !settings.Locked) != Rules.Shown(item, reading, !settings.Locked)) gesture.Cancel();
            readings[id] = reading; rowsDirty = registeredDirty = true;
        }
    }
    public void ClearReadings() { readings.Clear(); rowsDirty = registeredDirty = true; }
    public void Invalidate() { rowsDirty = registeredDirty = true; gesture.Cancel(); }
    public void CancelGesture() { gesture.Cancel(); overlayMove.Cancel(); }
    private CountReading Reading(Guid id) => readings.GetValueOrDefault(id, new(null, PluginText.Get("WaitingForItemCount")));
    public void Draw(bool loggedIn)
    {
        if (languageChanged) ApplyLanguage();
        if (settings.Visible && loggedIn) DrawOverlay(); else CancelGesture();
        if (ConfigOpen) fonts.Draw(surfaces, drawSettings);
    }
    private void DrawLanguage()
    {
        var language = displayedEnglish ? 0 : 1;
        if (!ui.LanguageSelector(ref language)) return;
        settings.DisplayLanguage = language == 0 ? "en" : "ja";
        languageChanged = true;
        store.QueueSave(System.Diagnostics.Stopwatch.GetTimestamp());
    }
    private void ApplyLanguage()
    {
        if (languageChanged) PluginText.SetLanguage(settings.DisplayLanguage, japaneseClient: true);
        displayedEnglish = PluginText.IsEnglish;
        workspace.UseEnglish = displayedEnglish;
        workspace.UpdateLabels(Definition);
        overlayFontChoices = [new("default", PluginText.Get("DalamudDefault")), new("axis", "FF14 Axis")];
        ruleChoices = [new("always", PluginText.Get("NoCondition")), new("above", PluginText.Get("AtOrAboveThreshold")), new("below", PluginText.Get("AtOrBelowThreshold"))];
        visibilityChoices = [new("always", PluginText.Get("AlwaysShow")), new("show-above", PluginText.Get("ShowAtOrAboveThreshold")),
            new("hide-above", PluginText.Get("HideAtOrAboveThreshold")), new("show-below", PluginText.Get("ShowAtOrBelowThreshold")),
            new("hide-below", PluginText.Get("HideAtOrBelowThreshold"))];
        directionChoices = [new("down", PluginText.Get("TopToBottom")), new("up", PluginText.Get("BottomToTop")),
            new("right", PluginText.Get("LeftToRight")), new("left", PluginText.Get("RightToLeft"))];
        reclickChoices = [new("ignore", PluginText.Get("Ignore")), new("cancel", PluginText.Get("CancelTheCurrentRun")),
            new("restart", PluginText.Get("CancelAndRunTheClickedItem"))];
        catalog.SetLanguage(displayedEnglish ? ClientLanguage.English : ClientLanguage.Japanese);
        RefreshSearch();
        tokenGroups = null;
        checkedCommands = null;
        Invalidate();
        languageChanged = false;
    }
    private void RefreshSearch()
    {
        var query = search.Trim();
        results = query.Length == 0 ? [] : catalog.All
            .Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Id).ToList();
    }
    private void DrawSettingsContent()
    {
        var page = workspace.State.PageId;
        if (page == "registered" && settings.Items.Count > 0 && workspace.AvailableWidth >= RegisteredColumnsBreakpoint)
        {
            workspace.Columns("registered", 184, float.MaxValue, RegisteredList, RegisteredDetail);
            return;
        }

        workspace.PageScrollPane(page, () =>
        {
            switch (page)
            {
                case "registered":
                    if (settings.Items.Count > 0)
                        workspace.Card("registered-list", PluginText.Get("TrackedItems2"), 280, RegisteredList, null, autoHeight: false);
                    RegisteredDetail();
                    break;
                case "add": Search(); break;
                case "layout": Appearance(); break;
                case "extras": Extras(); break;
            }
        });
    }

    private void RegisteredList()
    {
        if (registeredDirty)
        {
            registeredItems.Clear();

            foreach (var item in settings.Items)
            {
                var info = catalog.Find(item.ItemId);
                var name = info?.Name ?? $"ID {item.ItemId}";
                var texture = info == null ? null : textures.GetFromGameIcon(new GameIconLookup(info.Icon));
                registeredItems.Add(new(item.Id.ToString(), $"{name}  {Reading(item.Id).Text}")
                {
                    SharedTexture = texture,
                    Enabled = item.Enabled
                });
            }
            registeredDirty = false;
        }
        if (selected is { } desired)
        {
            if (!Guid.TryParse(registeredList.SelectedId, out var existing) || existing != desired)
                registeredList.SelectedId = desired.ToString();
        }
        else registeredList.SelectedId = null;
        var result = workspace.SearchableList("registered-items", registeredItems, registeredList, PluginText.Get("SearchTrackedItems"));
        selected = Guid.TryParse(registeredList.SelectedId, out var selection) ? selection : null;
        if (result.ToggledId is { } toggled && result.Enabled is { } enabled
            && Guid.TryParse(toggled, out var toggledId)
            && settings.Items.Find(item => item.Id == toggledId) is { } entry)
        {
            entry.Enabled = enabled;
            changed();
        }
        if (result.Move is { } move && Guid.TryParse(move.SourceId, out var source)
            && Guid.TryParse(move.TargetId, out var target))
        {
            var sourceIndex = settings.Items.FindIndex(item => item.Id == source);
            var targetIndex = settings.Items.FindIndex(item => item.Id == target);
            var destination = targetIndex + (move.AfterTarget ? 1 : 0);
            if (sourceIndex < destination) destination--;
            if (sourceIndex >= 0 && targetIndex >= 0 && RegisteredOrder.Move(settings.Items, source, destination))
                changed();
        }
    }
    private void RegisteredDetail()
    {
        if (settings.Items.Count == 0) { workspace.Flow.Text(PluginText.Get("UseAddItemsToStartTracking")); return; }
        var e = settings.Items.Find(x => x.Id == selected) ?? settings.Items[0];
        selected = e.Id;
        var info = catalog.Find(e.ItemId);
        workspace.SelectionContext(registeredList, info?.Name ?? $"ID {e.ItemId}");
        workspace.Card("display", "", 200, () =>
        {
            if (info != null) { workspace.TextureIcon(ItemIcon(info), 32); workspace.SameLine(); }
            workspace.HeadingText(info?.Name ?? PluginText.Format("UnknownItemID", e.ItemId), false);
            workspace.Badge(PluginText.IsEnglish ? "Selected" : "選択中", workspace.Flow.Theme.Accent, compact: true);
            workspace.Flow.Muted(PluginText.Format("Count", Reading(e.Id).Text));
            form.CardDivider();
            if (form.Checkbox("item-enabled-" + e.Id, PluginText.Get("Enabled"), ref e.Enabled)) changed();
            if (form.Checkbox("item-icon-only", PluginText.Get("ShowIconOnly"), ref e.IconOnly)) changed();
            int visibility = (int)e.Visibility;
            if (form.Choice("visibility", PluginText.Get("VisibilityRule"), PluginText.Get("ThresholdsAreInclusiveItemsRemainVisible"), ref visibility, visibilityChoices)) { e.Visibility = (VisibilityRule)visibility; changed(); }
            if (e.Visibility != VisibilityRule.Always && form.Integer("visibility-threshold", PluginText.Get("Threshold"), ref e.VisibilityThreshold, min: 0)) changed();
        });
        workspace.Card("color", PluginText.Get("TextColor"), 160, () =>
        {
            if (form.Checkbox("highlight", PluginText.Get("ChangeColorWhenTheConditionIs"), ref e.Highlight, enabled: !e.IconOnly)) changed();
            if (!e.Highlight) return;
            ImGui.BeginDisabled(e.IconOnly);
            try
            {
                int rule = (int)e.Rule;
                if (form.Choice("rule", PluginText.Get("ColorRule"), "", ref rule, ruleChoices)) { e.Rule = (DisplayRule)rule; changed(); }
                if (e.Rule == DisplayRule.Always) return;
                if (form.Integer("threshold", PluginText.Get("Threshold"), ref e.Threshold, min: 0)) changed();
                if (ui.ColorInput("color", PluginText.Get("TextColor"), ref e.WarningColor)) changed();
            }
            finally { ImGui.EndDisabled(); }
        });

        if (commandEditorItem != e.Id)
        {
            commandEditorItem = e.Id;
            commandEditorId = e.Id.ToString();
            commandEditor = new();
        }
        workspace.Card("click", PluginText.Get("OnClick"), 240, () =>
        {
            form.Editor(commandEditorId, PluginText.Get("CommandsUpToLines"), PluginText.Get("EndALineWithWaitThrough"), () =>
            {
                if (ui.InputCommands("commands", "", ref e.Command, commandEditor, height: 110, maxLength: 3000)) changed();
            });
            workspace.Flow.Muted(PluginText.Get("ExampleTpAetheryteNameWithTeleporter"));
            if (checkedCommands != e.Command) { checkedCommands = e.Command; commandsValid = CommandSequence.TryParseSteps(e.Command, out _, out commandError); }
            if (!string.IsNullOrWhiteSpace(e.Command) && !commandsValid) workspace.Flow.Text(commandError);
        });
        workspace.Card("registration", PluginText.Get("Tracking"), 100, () =>
        {
            if (workspace.Flow.Command("remove", PluginText.Get("StopTracking"), CommandRole.Destructive))
            {
                settings.Items.Remove(e);
                readings.Remove(e.Id);
                selected = null;
                changed();
            }
        });
    }

    private void Search()
    {
        workspace.Card("tokens", PluginText.Get("CurrencyList"), 140, () =>
        {
            var tokens = catalog.CurrentTokens;
            if (tokens.Count > 0)
            {
                tokenGroups ??= Enum.GetValues<CurrencyGroup>().Select(group => new UiChoiceGroup(CurrencyGroups.Name(group),
                    tokens.Where(token => token.Group == group).Select(token => new UiChoice(token.Id.ToString(), token.Name)).ToArray())).ToArray();
                var token = catalog.Find(selectedTokenId) ?? tokens[0];
                var key = token.Id.ToString();
                var previewWidth = 0f;
                var selectedTokenChanged = false;
                form.Editor("current-token", PluginText.Get("Currency"), "", () =>
                {
                    ImGui.SetNextItemWidth(-1);
                    selectedTokenChanged = ui.GroupedDropdown("choice", "", token.Name, ref key, tokenGroups);
                    previewWidth = ImGui.GetItemRectSize().X - ImGui.GetFrameHeight() - ui.Metrics.Px(16);
                });
                if (selectedTokenChanged)
                {
                    var itemId = uint.Parse(key);
                    for (var i = 0; i < tokens.Count; i++)
                    {
                        if (tokens[i].Id != itemId) continue;
                        token = tokens[i];
                        selectedTokenId = token.Id;
                        break;
                    }
                }
                if (ImGui.CalcTextSize(token.Name).X > previewWidth) workspace.Flow.Muted(token.Name);
                workspace.TextureIcon(ItemIcon(token), 32);
                var exists = settings.Items.Any(x => x.ItemId == token.Id);
                if (exists) workspace.Badge(PluginText.Get("AlreadyTracked"), workspace.Flow.Theme.Muted);
                else if (workspace.Flow.Command("add-token", PluginText.Get("Add"), CommandRole.Primary,
                    enabled: settings.Items.Count < 200, glyph: FontAwesomeIcon.Plus.ToIconString()))
                    AddItem(token);
            }
            if (catalog.TokenError.Length > 0) workspace.Flow.Text(catalog.TokenError);
        });

        workspace.Card("name-search", PluginText.Get("SearchByName"), 150, () =>
        {
            workspace.Flow.Muted(PluginText.Get("SearchByPartOfAnEnglish"));
            if (ui.SearchInput("search", ref search, PluginText.Get("EnterAnEnglishName"), maxLength: 100)) RefreshSearch();
            if (catalog.Error.Length > 0) workspace.Flow.Text(catalog.Error);
            workspace.Flow.Muted(PluginText.Format("ResultsN0FirstShownTracked", results.Count, settings.Items.Count));
        });
        foreach (var result in results.Take(200))
        {
            workspace.TextureIcon(ItemIcon(result), 24);
            workspace.SameLine();
            var exists = settings.Items.Any(x => x.ItemId == result.Id);
            if (workspace.Flow.Command("add-" + result.Id, $"{result.Name}  [ID {result.Id}]" + (exists ? PluginText.Get("Tracked") : PluginText.Get("Add2")),
                enabled: !exists && settings.Items.Count < 200))
                AddItem(result);
        }
    }

    private void AddItem(ItemInfo info)
    {
        if (settings.Items.Count >= 200 || settings.Items.Any(x => x.ItemId == info.Id)) return;
        var item = new TrackedItem { ItemId = info.Id };
        settings.Items.Add(item); selected = item.Id; changed();
    }
    private void Appearance()
    {
        if (workspace.State.TabId == "size")
        {
            workspace.Card("text", PluginText.Get("Text"), 340, DrawTextStyle, ResetTextStyle);
            workspace.Card("icon", PluginText.Get("Icons"), 120, DrawIconStyle);
            workspace.Card("spacing", PluginText.Get("Spacing"), 120, DrawSpacingStyle);
            workspace.Card("background", PluginText.Get("Background"), 120, DrawBackgroundStyle);
            return;
        }
        workspace.Card("layout", PluginText.Get("PlacementAndVisibility"), 400, DrawPlacement);
        workspace.Card("inventory", PluginText.Get("ItemsCounted"), 100, () =>
            workspace.Flow.Muted(PluginText.Get("CountsNQAndHQItemsIn")));
    }

    private void DrawPlacement()
    {
        if (form.Checkbox("visible", PluginText.Get("ShowOverlay"), ref settings.Visible)) changed();
        if (form.Checkbox("names", PluginText.Get("ShowItemNames"), ref settings.ShowNames)) changed();
        if (form.Checkbox("count-before-icon", PluginText.Get("ShowTheCountToTheLeft"), ref settings.CountBeforeIcon)) changed();
        workspace.Flow.Muted(PluginText.Get("NamesAreHiddenForIconOnly"));
        form.CardDivider();
        ui.SectionHeader(PluginText.Get("Placement"), "");
        var demo = !settings.Locked;
        if (form.Checkbox("demo", PluginText.Get("DemoPositioning"), ref demo)) { settings.Locked = !demo; changed(); }
        workspace.Flow.Muted(demo ? PluginText.Get("ShowsAllEnabledItemsDragThe") : PluginText.Get("NormalModeAppliesVisibilityRulesLeft"));
        workspace.Flow.Muted(PluginText.Get("AltDragToMoveTheOverlay"));
        var direction = (int)settings.Direction;
        if (ui.RadioGroup("direction", PluginText.Get("Direction"), ref direction, directionChoices))
        {
            settings.Direction = (OverlayDirection)direction;
            changed();
        }
        if (form.Checkbox("icon-only-horizontal", PluginText.Get("ArrangeIconOnlyItemsSideBy"), ref settings.IconOnlyHorizontal, enabled: settings.Direction is OverlayDirection.Down or OverlayDirection.Up)) changed();
        workspace.Flow.Muted(PluginText.Get("ConsecutiveIconsShareARowEven"));
        if (workspace.Flow.Command("reset-position", PluginText.Get("MoveToTheTopLeft")))
        {
            var position = ImGui.GetMainViewport().Pos + new Vector2(100, 100);
            if (settings.PositionIsAnchor && settings.Position == position) return;
            settings.Position = position;
            settings.PositionIsAnchor = true;
            overlayMove.Cancel();
            changed();
        }
    }

    private void DrawTextStyle()
    {
        if (form.Choice("font", PluginText.Get("Font"), "", ref settings.TextFont, overlayFontChoices)) changed();
        DrawSize("textsize", PluginText.Get("TextSize"), ref settings.TextSize, Defaults.TextSize, 10, 40);
        form.CardDivider();
        if (form.EnabledSlider("outline-strength", PluginText.Get("OutlineStrength"), ref settings.TextOutline, ref settings.OutlineStrength, .1f, 3, "%.1f")) changed();
        if (ui.ColorInput("outline-color", PluginText.Get("OutlineColor"), ref settings.OutlineColor, enabled: settings.TextOutline)) changed();
    }

    private void ResetTextStyle() { if (settings.RestoreTextStyle(Defaults)) changed(); }

    private void DrawSize(string id, string label, ref float value, float fallback, float minimum, float maximum)
    {
        if (form.Decimal(id, label + " (px)", ref value, step: 1, min: minimum, max: maximum)) changed();
        if (ResetValue(id) && Settings.RestoreSize(ref value, fallback)) changed();
    }

    private bool ResetValue(string id) => ui.ResetValueButton(id + "-reset",
        PluginText.IsEnglish ? "Reset to default" : "既定値に戻す");

    private void DrawIconStyle() =>
        DrawSize("iconsize", PluginText.Get("IconSize"), ref settings.IconSize, Defaults.IconSize, 16, 96);

    private void DrawSpacingStyle() =>
        DrawSize("spacing", PluginText.Get("ItemSpacing"), ref settings.Spacing, Defaults.Spacing, 0, 60);

    private void DrawBackgroundStyle()
    {
        var opacity = settings.Background * 100;
        if (form.Decimal("background", PluginText.Get("BackgroundOpacity") + " (%)", ref opacity, step: 5, min: 0, max: 100))
        {
            settings.Background = opacity / 100;
            changed();
        }
        if (ResetValue("background") && Settings.RestoreSize(ref settings.Background, Defaults.Background)) changed();
    }

    private void Extras()
    {
        if (workspace.State.TabId == "commands")
            workspace.Card("command-run", PluginText.Get("CommandExecution"), 320, DrawCommandOptions);
        else workspace.Card("teleport", PluginText.Get("TeleportCommands"), 250, DrawTeleportOptions);
    }

    private void DrawTeleportOptions()
    {
        if (form.Checkbox("teleport-copy-enabled", PluginText.Get("EnableTeleportCommandCopying"), ref settings.TeleportCommandCopyEnabled)) changed();
        ui.Field("teleport-options", "", () =>
        {
            workspace.Flow.Muted(PluginText.Get("RightClickAnAetheryteInThe"));
            workspace.Flow.Muted(PluginText.Get("PasteAndRunTheCommandWith"));
            workspace.Flow.Muted(PluginText.Get("SomeDestinationsSuchAsSharedHouses"));
            var provider = (int)settings.TeleportCommandProvider;
            if (ui.RadioGroup("teleport-provider", PluginText.Get("CommandProvider"), ref provider, ProviderChoices))
            {
                settings.TeleportCommandProvider = (TeleportCommandProvider)provider;
                changed();
            }
        }, new() { Enabled = settings.TeleportCommandCopyEnabled });
    }

    private void DrawCommandOptions()
    {
        if (workspace.Flow.Command("cancel-command-run", PluginText.Get("CancelRun"), enabled: scheduler.Active)) scheduler.Cancel(PluginText.Get("CancelledManually"));
        if (form.Integer("command-hold-timeout", PluginText.Get("HoldTimeoutSeconds"), ref settings.CommandHoldTimeoutSeconds, min: 5, max: 120)) changed();
        workspace.Flow.Muted(PluginText.Get("CommandsPauseDuringTransitionsAndCutscenes"));
        var behavior = (int)settings.CommandReclickBehavior;
        if (ui.RadioGroup("reclick", PluginText.Get("ClickingAnIconDuringARun"), ref behavior, reclickChoices))
        {
            settings.CommandReclickBehavior = (ReclickBehavior)behavior;
            changed();
        }
        workspace.Flow.Muted(PluginText.Get("CommandsThatHaveAlreadyBeenSent"));
    }
    private ImTextureID? ItemIcon(ItemInfo info)
        => textures.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrDefault()?.Handle;

    private void DrawOverlay()
    {
        if (rowsDirty)
        {
            overlayRows.Clear();
            measureRows.Clear();
            geometry.Invalidate();
            foreach (var e in settings.Items)
            {
                var count = Reading(e.Id);
                // Keep the saved anchor, not an invisible row or its dimensions.
                if (!Rules.Shown(e, count, !settings.Locked)) continue;
                var info = catalog.Find(e.ItemId);
                var name = info?.Name ?? $"ID {e.ItemId}";
                var label = Rules.Label(settings, e, name, count);
                overlayRows.Add(new(e, info, count, e.Id.ToString(), name, label));
                measureRows.Add(new(label, e.IconOnly));
            }
            rowsDirty = false;
        }
        var hasVisible = overlayRows.Count > 0;
        if (!hasVisible && settings.Locked) { CancelGesture(); return; }
        var movingThisFrame = overlayMove.Active;
        if (overlayMove.Update(ImGui.GetMousePos(), ImGui.IsMouseDown(ImGuiMouseButton.Left), ImGui.IsMouseReleased(ImGuiMouseButton.Left), out var movedAnchor)
            && movedAnchor != settings.Position)
        {
            settings.Position = movedAnchor;
            positionChanged();
        }
        var scale = ImGuiHelpers.GlobalScale;
        using var selectedFont = settings.TextFont == 1 && axisFont.Available ? axisFont.Lock() : null;
        var textFont = selectedFont?.ImFont ?? default;
        var textSizePx = settings.TextSize * scale;
        using (workspace.Flow.PushFont(textFont))
        {
            var fontSize = ImGui.GetFontSize();
            geometry.Update(measureRows, new(scale, fontSize, ImGui.GetFont().GetHashCode(),
                settings.IconSize, settings.TextSize, settings.Spacing, settings.Direction, settings.IconOnlyHorizontal, settings.CountBeforeIcon), MeasureLabel);
        }
        var iconSize = settings.IconSize * scale;
        var outlineRadius = settings.TextOutline && settings.OutlineColor.W > 0 ? settings.OutlineStrength * scale : 0;
        var outlineColor = ImGui.ColorConvertFloat4ToU32(settings.OutlineColor);
        var placements = geometry.Placements;
        var minimum = geometry.Minimum;
        var maximum = geometry.Maximum;
        var first = geometry.First;
        var padding = ImGui.GetStyle().WindowPadding;
        var titleHeight = settings.Locked ? 0 : ImGui.GetFontSize() + 2 * ImGui.GetStyle().FramePadding.Y;
        if (!settings.PositionIsAnchor)
        {
            settings.Position = OverlayAnchor.FromLegacyWindow(settings.Position, first, minimum, padding, titleHeight);
            settings.PositionIsAnchor = true;
            positionChanged();
        }
        minimum -= first; maximum -= first;
        if (!hasVisible) { minimum = Vector2.Zero; maximum = new(300 * scale, 30 * scale); }
        if (outlineRadius > 0 && hasVisible)
        {
            minimum -= new Vector2(outlineRadius);
            maximum += new Vector2(outlineRadius);
        }
        ImGui.SetNextWindowPos(OverlayAnchor.WindowPosition(settings.Position, minimum, padding, titleHeight), ImGuiCond.Always);
        var windowSize = maximum - minimum + padding * 2 + new Vector2(0, titleHeight);
        ImGui.SetNextWindowSize(Vector2.Max(windowSize, ImGui.GetStyle().WindowMinSize), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(settings.Background);
        var flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        if (settings.Locked) flags |= ImGuiWindowFlags.NoTitleBar;
        var visible = ImGui.Begin(PluginText.Get("SpendMeMaybeDemo"), flags);
        Guid hovered = Guid.Empty;
        try
        {
            if (!visible) { CancelGesture(); return; }
            var openSettings = ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
            if (openSettings)
            {
                ConfigOpen = true;
                gesture.Cancel();
            }
            var windowPosition = ImGui.GetWindowPos();
            // The title bar lies outside the content clip rectangle: do not clip this hit test.
            var overTitle = titleHeight > 0 && ImGui.IsMouseHoveringRect(windowPosition,
                windowPosition + new Vector2(ImGui.GetWindowSize().X, titleHeight), false);
            if (overlayMove.TryBegin(!settings.Locked, ImGui.GetIO().KeyAlt,
                ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem), overTitle,
                ImGui.IsMouseClicked(ImGuiMouseButton.Left), settings.Position, ImGui.GetMousePos()))
            {
                movingThisFrame = true;
            }
            if (movingThisFrame || ImGui.GetIO().KeyAlt) gesture.Cancel();
            var contentOrigin = ImGui.GetCursorScreenPos();
            // Use the actual content origin in case the host adjusted window decoration.
            var origin = contentOrigin - minimum;
            gesture.Move(ImGui.GetMousePos(), 5 * scale);
            for (var index = 0; index < overlayRows.Count; index++)
            {
                var row = overlayRows[index];
                var e = row.Entry; var count = row.Count;
                var info = row.Info;
                var (position, size, textSize) = placements[index];
                var cursor = origin + position - first;
                if (openSettings && ImGui.IsMouseHoveringRect(cursor, cursor + size))
                {
                    selected = e.Id;
                    registeredList.Search = "";
                    workspace.Select("registered");
                }
                var reversed = settings.CountBeforeIcon && row.Label.Length > 0;
                var iconPosition = cursor + new Vector2(reversed ? textSize.X + 8 * scale : 0, 0);
                var textPosition = cursor + new Vector2(reversed ? 0 : iconSize + 8 * scale, (size.Y - textSize.Y) / 2);
                ImGui.SetCursorScreenPos(iconPosition);
                ImGui.InvisibleButton(row.Key, new Vector2(iconSize));
                var over = ImGui.IsItemHovered();
                if (over)
                {
                    hovered = e.Id;
                    ui.Scale = scale;
                    ui.Tooltip(() =>
                    {
                        ImGui.TextUnformatted(row.Name); ImGui.TextUnformatted(PluginText.Get("Count2") + count.Text);
                        if (count.Count == null) ImGui.TextUnformatted(count.Reason);
                        ImGui.TextUnformatted(string.IsNullOrWhiteSpace(e.Command) ? PluginText.Get("CommandNone") : PluginText.Get("Command") + e.Command);
                        if (!settings.Locked) ImGui.TextUnformatted(PluginText.Get("CommandsAreDisabledInDemoMode"));
                        ImGui.TextUnformatted(PluginText.Get("AltDragToMove"));
                        ImGui.TextUnformatted(PluginText.Get("RightClickToOpenSettings"));
                        DrawExecutionStatus();
                    });
                    if (settings.Locked && !movingThisFrame && !ImGui.GetIO().KeyAlt && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) gesture.Begin(e.Id, ImGui.GetMousePos());
                }
                var draw = ImGui.GetWindowDrawList();
                var wrap = info == null ? null : textures.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrDefault();
                if (wrap != null) draw.AddImage(wrap.Handle, iconPosition, iconPosition + new Vector2(iconSize));
                else draw.AddText(iconPosition + new Vector2(iconSize * .35f, iconSize * .2f), 0xffffffff, "?");
                var color = Rules.Highlighted(e, count) ? e.WarningColor : Vector4.One;
                if (row.Label.Length > 0)
                {
                    using var labelFont = workspace.Flow.PushFont(textFont);
                    var font = ImGui.GetFont();
                    if (outlineRadius > 0)
                        foreach (var direction in OutlineDirections)
                            draw.AddText(font, textSizePx, textPosition + direction * outlineRadius, outlineColor, row.Label);
                    draw.AddText(font, textSizePx, textPosition, ImGui.ColorConvertFloat4ToU32(color), row.Label);
                }
                ImGui.SetCursorScreenPos(cursor); ImGui.Dummy(size);
            }
            if (!hasVisible && !settings.Locked) ImGui.TextUnformatted(PluginText.Get("NoItemsToDisplayRightClick"));
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                if (gesture.Release(hovered, hovered != Guid.Empty, settings.Locked && !movingThisFrame && !ImGui.GetIO().KeyAlt))
                {
                    var e = settings.Items.FirstOrDefault(x => x.Id == hovered);
                    if (e != null) submit(e);
                }
            }
            else if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) gesture.Cancel();
        }
        finally { ImGui.End(); }
    }
    private void DrawExecutionStatus()
    {
        var status = scheduler.Status();
        if (status.State == CommandRunState.Idle) return;
        ImGui.Separator();
        ImGui.TextUnformatted((scheduler.Active ? PluginText.Get("CurrentItem") : PluginText.Get("LastItem")) + status.Currency);
        var description = status.State switch
        {
            CommandRunState.Sending => PluginText.Get("Queued"),
            CommandRunState.Waiting => PluginText.Get("Waiting"),
            CommandRunState.Holding => PluginText.Get("OnHold"),
            CommandRunState.Stabilizing => PluginText.Get("CheckingReadiness"),
            CommandRunState.Completed => PluginText.Get("Complete"),
            _ => PluginText.Get("Cancelled") + status.Reason,
        };
        ImGui.TextUnformatted(PluginText.Get("Status") + description);
        var label = status.State switch { CommandRunState.Waiting => PluginText.Get("WaitRemaining"), CommandRunState.Holding => PluginText.Get("HoldTimeoutIn"), CommandRunState.Stabilizing => PluginText.Get("ReadinessCheckRemaining"), _ => "" };
        if (label.Length > 0) ImGui.TextUnformatted(PluginText.Format("S", label, Math.Ceiling(status.RemainingSeconds * 10) / 10));
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CancelGesture();
        try { windows.RemoveAllWindows(); }
        finally
        {
            try { workspace.Dispose(); }
            finally
            {
                workspace.Persistence.SaveRequested -= SaveUiPreferences;
                try { UpdateSaveStatus(store.SavePending(settings, System.Diagnostics.Stopwatch.GetTimestamp(), flush: true)); }
                finally { UiResourceDisposal.DisposeAll([fonts, axisFont]); }
            }
        }
    }
}
