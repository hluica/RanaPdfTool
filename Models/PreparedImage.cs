namespace RanaPdfTool.Models;

/// <summary>An image ready to be embedded into a PDF page.</summary>
public sealed record PreparedImage(
    string SourcePath,
    string ImagePath,
    ImageMetadata Metadata,
    bool ConvertedToJpeg,
    int PlacementOrientation)
{
    public int DisplayWidth => Metadata.DisplayWidth;
    public int DisplayHeight => Metadata.DisplayHeight;
}

public sealed record PreparedImageBatch(
    IReadOnlyList<PreparedImage?> Items,
    IReadOnlyList<ProcessingFailure> Failures);
