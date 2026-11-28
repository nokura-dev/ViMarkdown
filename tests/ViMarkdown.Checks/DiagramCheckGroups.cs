// Canonical suites run once even when a step and category overlap.
internal static class DiagramCheckGroups
{
    public static readonly string[] All =
    [
        nameof(DiagramModelChecks), nameof(DiagramStorageChecks), nameof(DiagramCanvasChecks),
        nameof(DiagramRenderingChecks), nameof(DiagramImportChecks), nameof(DiagramLifecycleChecks),
        nameof(DiagramStep1Checks), nameof(DiagramStep2Checks), nameof(DiagramStep3Checks), nameof(DiagramEditingChecks), nameof(DiagramConnectorChecks),
        nameof(DiagramStep4Checks), nameof(DiagramStep5Checks), nameof(DiagramStep6Checks),nameof(DiagramStructureChecks),nameof(DiagramAssetChecks),nameof(DiagramStep7Checks),nameof(DiagramExportChecks),nameof(DiagramStep8Checks)
    ];
    public static string[] Step(string number) => number switch
    {
        "1" => [nameof(DiagramModelChecks), nameof(DiagramStorageChecks), nameof(DiagramStep1Checks)],
        "2" => [nameof(DiagramModelChecks), nameof(DiagramCanvasChecks), nameof(DiagramRenderingChecks), nameof(DiagramImportChecks), nameof(DiagramStep2Checks)],
        "3" => [nameof(DiagramModelChecks), nameof(DiagramStorageChecks), nameof(DiagramLifecycleChecks), nameof(DiagramStep3Checks)],
        "4" => [nameof(DiagramModelChecks),nameof(DiagramEditingChecks),nameof(DiagramStep4Checks)],
        "5" => [nameof(DiagramEditingChecks),nameof(DiagramStep5Checks)],
        "6" => [nameof(DiagramConnectorChecks),nameof(DiagramEditingChecks),nameof(DiagramStep6Checks)],
        "7" => [nameof(DiagramStructureChecks),nameof(DiagramAssetChecks),nameof(DiagramStep7Checks)],
        "8" => [nameof(DiagramExportChecks),nameof(DiagramStep8Checks)],
        _ => throw new ArgumentException("実装済みのダイアグラムステップは1〜8です: " + number)
    };
    public static string[] Category(string name) => name.ToLowerInvariant() switch
    {
        "diagram-model" => [nameof(DiagramModelChecks),nameof(DiagramConnectorChecks)],
        "diagram-storage" => [nameof(DiagramStorageChecks), nameof(DiagramStep1Checks), nameof(DiagramStep3Checks),nameof(DiagramStep6Checks)],
        "diagram-canvas" => [nameof(DiagramCanvasChecks),nameof(DiagramEditingChecks),nameof(DiagramStep2Checks),nameof(DiagramStep4Checks),nameof(DiagramStep5Checks),nameof(DiagramStep6Checks)],
        "diagram-rendering" => [nameof(DiagramRenderingChecks),nameof(DiagramConnectorChecks),nameof(DiagramEditingChecks),nameof(DiagramStep2Checks),nameof(DiagramStep4Checks),nameof(DiagramStep6Checks)],
        "diagram-import" => [nameof(DiagramImportChecks),nameof(DiagramEditingChecks), nameof(DiagramStep2Checks)],
        "diagram-editing" => [nameof(DiagramEditingChecks),nameof(DiagramStep4Checks),nameof(DiagramStep5Checks)],
        "diagram-connectors" => [nameof(DiagramConnectorChecks),nameof(DiagramStep6Checks)],
        "diagram-structures" => [nameof(DiagramStructureChecks),nameof(DiagramStep7Checks)],
        "diagram-assets" => [nameof(DiagramAssetChecks),nameof(DiagramStep7Checks)],
        "diagram-export" => [nameof(DiagramExportChecks),nameof(DiagramStep8Checks)],
        "diagram-recovery" => [nameof(DiagramLifecycleChecks), nameof(DiagramStep3Checks)],
        _ => throw new ArgumentException("不明なテストカテゴリ: " + name)
    };
}
