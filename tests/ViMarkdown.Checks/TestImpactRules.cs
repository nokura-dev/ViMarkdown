// These are conservative runtime dependencies, including routed events and reflection.
// A new/unmapped input is shared by every suite until its impact is reviewed here.
internal static class TestImpactRules
{
    private static readonly string[] GuiSuites =
    [
        nameof(MarkdownSyntaxChecks), nameof(NavigationChecks), nameof(PageInkAlignmentChecks),
        nameof(ModeAlignmentChecks), nameof(InsertLineEmphasisChecks), nameof(MarkdownHighlightChecks),
        nameof(EditorViewChecks), nameof(PaneNavigationChecks), nameof(FocusChecks), nameof(ImeChecks), nameof(TrashChecks),
        nameof(WorkspaceChecks), nameof(WorkspaceSearchChecks), nameof(WorkspaceShortcutChecks),
        nameof(WorkspaceMenuChecks), nameof(DetachedEditorChecks), nameof(PageMoveChecks), nameof(WindowPlacementChecks),
        nameof(WorkspacePaneChecks), nameof(HistoryChecks), nameof(VimCommandChecks),
        nameof(MovementAuditChecks), nameof(LineEndEditingChecks), nameof(ParagraphNavigationChecks), nameof(LineBreakChecks), nameof(ScrollChecks),
        nameof(DiagramLifecycleChecks), nameof(DiagramOpenSaveChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)
    ];
    private static readonly string[] Exports = [nameof(ExportChecks), nameof(DocxChecks), nameof(D2Checks)];
    private static readonly Dictionary<string, string[]> Sources = BuildSources();

    private static Dictionary<string, string[]> BuildSources()
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        void Add(string[] suites, params string[] files)
        {
            foreach (var file in files) result.Add("src/ViMarkdown/" + file + ".cs", suites);
        }
        Add(GuiSuites, "VimKeyMap", "VimInput", "VimCommands", "VimNavigation", "VimEditing",
            "VimClipboard", "VimSearch", "VimRegex", "SourceNavigation", "DisplayNavigation", "MacInputMode",
            "ImeComposition", "WorkspaceLayout", "WorkspacePanes", "WorkspaceActions", "WorkspaceDialogs",
            "WorkspacePageMove", "WorkspaceShortcuts", "WorkspaceFocus", "WindowPlacement", "TimelineNavigation");
        Add(GuiSuites.Concat(Exports).ToArray(), "WorkspaceOrdering", "TimelinePeriods", "ExportTools", "WorkspaceContextMenus");
        Add(GuiSuites.Concat([nameof(MediaChecks), nameof(ImageSizingChecks)]).ToArray(), "MediaEditing");
        Add([nameof(MediaChecks), nameof(DiagramClipboardChecks)], "ClipboardImageData");
        Add(GuiSuites.Concat([nameof(TrashChecks)]).Distinct().ToArray(), "WorkspaceTrash");
        Add([nameof(WorkspaceSearchChecks)], "WorkspaceSearch");
        Add(GuiSuites, "WorkspaceSearchView", "WorkspaceSearchNavigation", "SearchHighlight");
        Add([nameof(MarkdownSyntaxChecks)], "MarkdownLinkLauncher");
        Add([nameof(D2Checks), nameof(D2PolicyChecks)], "D2Renderer", "D2Policy");
        Add(Exports, "MarkdownExport", "ExportFileNames");
        Add([nameof(DocxChecks)], "DocxExport");
        Add(DiagramCheckGroups.All, "DiagramDocument", "DiagramDraft", "DiagramShapeLibrary", "DiagramConnector", "DiagramStructure", "DiagramAsset",
            "DiagramCallout", "DiagramColors", "DiagramPorts");
        Add([nameof(TrashChecks), nameof(DiagramStorageChecks), nameof(DiagramCanvasChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks),
            nameof(DiagramOpenSaveChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)], "WorkspaceDiagrams");
        Add([nameof(DiagramStorageChecks), nameof(DiagramCanvasChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks), nameof(DiagramOpenSaveChecks),
            nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)], "WorkspaceDiagramDrafts");
        Add([nameof(DiagramCanvasChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks), nameof(DiagramOpenSaveChecks),
            nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)], "DiagramEditorWindow", "DiagramEditorProperties", "DiagramWindowPlacement", "DiagramEditorCommands", "DiagramEditorConnectorProperties");
        Add([nameof(DiagramCanvasChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks),
            nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)], "DiagramCanvas", "DiagramCanvasEditing", "DiagramCanvasConnectors");
        Add([nameof(DiagramRenderingChecks), nameof(DiagramCanvasChecks), nameof(DiagramImportChecks),
            nameof(DiagramLifecycleChecks), nameof(DiagramOpenSaveChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)], "DiagramRenderer", "DiagramConnectorGeometry");
        Add([nameof(DiagramCanvasChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks), nameof(DiagramOpenSaveChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks)], "WorkspaceDiagramEditor");
        Add([nameof(DiagramLifecycleChecks), nameof(DiagramDraftRecoveryChecks)], "WorkspaceDiagramRecovery");
        // Shared layout, projection, persistence, initialization, and rendering files
        // deliberately use the all-suite fallback (not just their direct unit tests).
        var editing=new[]{nameof(DiagramEditingChecks),nameof(DiagramConnectorChecks),nameof(DiagramShapeToolbarChecks),nameof(DiagramClipboardChecks),nameof(DiagramConnectorInteractionChecks)};
        foreach(var file in new[]{"DiagramCanvas","DiagramCanvasEditing","DiagramCanvasConnectors","DiagramEditorWindow","DiagramEditorProperties","DiagramEditorConnectorProperties","DiagramEditorCommands","DiagramRenderer","DiagramConnectorGeometry"})
            result["src/ViMarkdown/"+file+".cs"]=result["src/ViMarkdown/"+file+".cs"].Concat(editing).Distinct().ToArray();
        foreach(var file in new[]{"WorkspaceDiagrams","WorkspaceDiagramEditor"})
            result["src/ViMarkdown/"+file+".cs"]=result["src/ViMarkdown/"+file+".cs"].Concat(new[]{nameof(DiagramShapeToolbarChecks),nameof(DiagramClipboardChecks),nameof(DiagramConnectorInteractionChecks)}).Distinct().ToArray();
        var structures=new[]{nameof(DiagramStructureChecks),nameof(DiagramAssetChecks),nameof(DiagramStructurePersistenceChecks)};
        foreach(var file in new[]{"DiagramCanvas","DiagramCanvasEditing","DiagramCanvasConnectors","DiagramEditorWindow","DiagramEditorProperties","DiagramEditorCommands","DiagramRenderer","DiagramConnectorGeometry","WorkspaceDiagrams","WorkspaceDiagramEditor"})
            result["src/ViMarkdown/"+file+".cs"]=result["src/ViMarkdown/"+file+".cs"].Concat(structures).Distinct().ToArray();
        Add(DiagramCheckGroups.All,"DiagramCanvasStructure","DiagramEditorStructureProperties","DiagramStructureRenderer");
        var fileExports=new[]{nameof(DiagramExportChecks),nameof(DiagramFileRoundTripChecks)};
        foreach(var file in new[]{"DiagramRenderer","DiagramEditorWindow","DiagramCanvas","DiagramCanvasEditing","WorkspaceDiagrams","WorkspaceDiagramEditor","MarkdownExport","DocxExport","ExportTools"})
            result["src/ViMarkdown/"+file+".cs"]=result["src/ViMarkdown/"+file+".cs"].Concat(fileExports).Distinct().ToArray();
        Add(DiagramCheckGroups.All,"DiagramEditorFiles");
        Add(fileExports,"DiagramFileOutput");
        Add([nameof(DocxChecks), nameof(DiagramExportChecks)], "OfficeExport");
        Add([nameof(DiagramExportChecks)], "XlsxExport");
        Add(result["src/ViMarkdown/MarkdownExport.cs"], "MarkdownExportRewriter");
        Add(result["src/ViMarkdown/DiagramCanvas.cs"], "DiagramCanvasPointer");
        Add(result["src/ViMarkdown/DiagramRenderer.cs"], "DiagramConnectorDrawing");
        var diagramEditor = result["src/ViMarkdown/DiagramEditorWindow.cs"];
        Add(diagramEditor, "DiagramEditorLayout", "DiagramEditorPalette", "DiagramEditorPersistence", "DiagramDialogs");
        Add(diagramEditor.Append(nameof(WorkspaceMenuChecks)).ToArray(), "DiagramPicker");
        return result;
    }

    public static IReadOnlyList<string> ForFile(string path, IReadOnlyList<string> suites)
    {
        if (Sources.TryGetValue(path, out var affected)) return affected;
        if (path is "tests/ViMarkdown.Checks/DiagramTestSession.cs" or "tests/ViMarkdown.Checks/DiagramInteraction.cs") return DiagramCheckGroups.All;
        const string prefix = "tests/ViMarkdown.Checks/";
        if (path.StartsWith(prefix, StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (suites.Contains(name, StringComparer.Ordinal))
                return name == nameof(PageInkAlignmentChecks) ? [name, nameof(ModeAlignmentChecks)] :
                    name == nameof(ScrollChecks) ? [name, nameof(PaneNavigationChecks)] : [name];
        }
        if (path == "docs/markdown-features-sample.md") return [nameof(ProjectionChecks), nameof(VimCommandChecks)];
        return suites;
    }
}
