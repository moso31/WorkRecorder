namespace WorkflowRecorder.Layout;

public sealed class LayoutConfig
{
    public double MinNodeWidth { get; set; } = 136;
    public double MinNodeHeight { get; set; } = 48;

    public double NodePaddingX { get; set; } = 26;
    public double NodePaddingY { get; set; } = 20;

    public double MaxExpandWidthRatio { get; set; } = 0.35;
    public double MaxExpandHeightRatio { get; set; } = 0.25;

    public double MinExpandWidthThreshold { get; set; } = 280;
    public double MinExpandHeightThreshold { get; set; } = 130;

    public double TruncatedWidth { get; set; } = 220;
    public double TruncatedHeight { get; set; } = 82;

    public double MainHGap { get; set; } = 68;
    public double MainBranchIndentX { get; set; } = 36;
    public double MainBranchTrunkOffsetX { get; set; } = 16;
    public double MainBranchStartVGap { get; set; } = 36;

    public double BranchHGap { get; set; } = 54;
    public double BranchVGap { get; set; } = 28;

    public double TimelineVGap { get; set; } = 72;

    public double FontSize { get; set; } = 13.5;
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
}
