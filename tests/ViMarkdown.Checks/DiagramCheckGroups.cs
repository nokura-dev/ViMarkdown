// Canonical suites run once even when a step and category overlap.
internal static class DiagramCheckGroups
{
    private static readonly string[] Flows =
    [
        nameof(DiagramOpenSaveChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks),
        nameof(DiagramShapeToolbarChecks), nameof(DiagramClipboardChecks), nameof(DiagramConnectorInteractionChecks),
        nameof(DiagramStructurePersistenceChecks), nameof(DiagramFileRoundTripChecks)
    ];

    private static readonly Dictionary<string, string> LegacyNames = Flows
        .Select((name, index) => (OldName: $"DiagramStep{index + 1}Checks", Name: name))
        .ToDictionary(pair => pair.OldName, pair => pair.Name, StringComparer.OrdinalIgnoreCase);

    public static string ResolveSuiteName(string name) => LegacyNames.GetValueOrDefault(name, name);

    public static readonly string[] All =
    [
        nameof(DiagramModelChecks), nameof(DiagramStorageChecks), nameof(DiagramCanvasChecks),
        nameof(DiagramRenderingChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks),
        nameof(DiagramOpenSaveChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramDraftRecoveryChecks), nameof(DiagramEditingChecks), nameof(DiagramConnectorChecks),
        nameof(DiagramShapeToolbarChecks), nameof(DiagramClipboardChecks), nameof(DiagramConnectorInteractionChecks),nameof(DiagramStructureChecks),nameof(DiagramAssetChecks),nameof(DiagramStructurePersistenceChecks),nameof(DiagramExportChecks),nameof(DiagramFileRoundTripChecks)
    ];
    public static string[] Step(string number) => number switch
    {
        "1" => [nameof(DiagramModelChecks), nameof(DiagramStorageChecks), nameof(DiagramOpenSaveChecks)],
        "2" => [nameof(DiagramModelChecks), nameof(DiagramCanvasChecks), nameof(DiagramRenderingChecks), nameof(DiagramImportChecks), nameof(DiagramMarkdownIntegrationChecks)],
        "3" => [nameof(DiagramModelChecks), nameof(DiagramStorageChecks), nameof(DiagramLifecycleChecks), nameof(DiagramDraftRecoveryChecks)],
        "4" => [nameof(DiagramModelChecks),nameof(DiagramEditingChecks),nameof(DiagramShapeToolbarChecks)],
        "5" => [nameof(DiagramEditingChecks),nameof(DiagramClipboardChecks)],
        "6" => [nameof(DiagramConnectorChecks),nameof(DiagramEditingChecks),nameof(DiagramConnectorInteractionChecks)],
        "7" => [nameof(DiagramStructureChecks),nameof(DiagramAssetChecks),nameof(DiagramStructurePersistenceChecks)],
        "8" => [nameof(DiagramExportChecks),nameof(DiagramFileRoundTripChecks)],
        _ => throw new ArgumentException("実装済みのダイアグラムステップは1〜8です: " + number)
    };
    public static string[] Category(string name) => name.ToLowerInvariant() switch
    {
        "diagram-model" => [nameof(DiagramModelChecks),nameof(DiagramConnectorChecks)],
        "diagram-storage" => [nameof(DiagramStorageChecks), nameof(DiagramOpenSaveChecks), nameof(DiagramDraftRecoveryChecks),nameof(DiagramConnectorInteractionChecks)],
        "diagram-canvas" => [nameof(DiagramCanvasChecks),nameof(DiagramEditingChecks),nameof(DiagramMarkdownIntegrationChecks),nameof(DiagramShapeToolbarChecks),nameof(DiagramClipboardChecks),nameof(DiagramConnectorInteractionChecks)],
        "diagram-rendering" => [nameof(DiagramRenderingChecks),nameof(DiagramConnectorChecks),nameof(DiagramEditingChecks),nameof(DiagramMarkdownIntegrationChecks),nameof(DiagramShapeToolbarChecks),nameof(DiagramConnectorInteractionChecks)],
        "diagram-import" => [nameof(DiagramImportChecks), nameof(DiagramEditingChecks), nameof(DiagramMarkdownIntegrationChecks), nameof(DiagramFileRoundTripChecks)],
        "diagram-editing" => [nameof(DiagramEditingChecks),nameof(DiagramShapeToolbarChecks),nameof(DiagramClipboardChecks)],
        "diagram-connectors" => [nameof(DiagramConnectorChecks),nameof(DiagramConnectorInteractionChecks)],
        "diagram-structures" => [nameof(DiagramStructureChecks),nameof(DiagramStructurePersistenceChecks)],
        "diagram-assets" => [nameof(DiagramAssetChecks),nameof(DiagramStructurePersistenceChecks)],
        "diagram-clipboard" => [nameof(DiagramClipboardChecks), nameof(DiagramEditingChecks)],
        "diagram-export" => [nameof(DiagramExportChecks),nameof(DiagramFileRoundTripChecks)],
        "diagram-recovery" => [nameof(DiagramLifecycleChecks), nameof(DiagramDraftRecoveryChecks)],
        _ => throw new ArgumentException("不明なテストカテゴリ: " + name)
    };
}
