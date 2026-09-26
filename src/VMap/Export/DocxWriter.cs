using System.Text;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace VMap.Export;

/// <summary>A node's map capture: JPEG bytes, and whether it is a manual snip (embedded larger).</summary>
public sealed record NodeCapture(byte[]? Jpeg, bool Manual);

/// <summary>
/// Writes the Export Path document exactly as videoMap did (cs:2428-2597, 3260-3534):
/// the same paragraphs, runs, tables and inline drawings, no styles/settings/section
/// properties. The only changes: text is stripped of characters XML cannot hold (they
/// made videoMap's Save throw after all the captures, docs §9 F-53) and the picture
/// counter starts afresh per document.
/// </summary>
public sealed class DocxWriter
{
    // Sizes in EMU (1 cm = 360000 EMU), from videoMap cs:2261-2283.
    public const long ThreeCmEmu = 1080000L;
    public const long FullPageImageWidthEmu = 5580000L;   // 15.5 cm
    public const long FullPageImageHeightEmu = 7560000L;  // 21 cm
    public const long HalfPageImageEmu = 2880000L;        // 8 cm square
    // videoMap's comment called this "≈2.65 cm"; 2,650,000 EMU is 7.36 cm, and 7.36 cm is
    // what every exported document has shown, so the value is kept.
    public const long NodeCaptureEmu = 2650000L;
    private const int CellWidthTwips = 1701;              // 3 cm

    private long _picSeq;

    /// <summary>Builds the whole document in memory. Crops pin images through <paramref name="cropToJpeg"/>.</summary>
    public static byte[] Build(ExportPlan plan, byte[]? coverJpeg, IReadOnlyList<NodeCapture> captures, Func<string, byte[]?> cropToJpeg) =>
        new DocxWriter().Write(plan, coverJpeg, captures, cropToJpeg);

    private byte[] Write(ExportPlan plan, byte[]? coverJpeg, IReadOnlyList<NodeCapture> captures, Func<string, byte[]?> cropToJpeg)
    {
        using var ms = new MemoryStream();
        using (var word = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var mainPart = word.AddMainDocumentPart();
            mainPart.Document = new Document();
            var body = mainPart.Document.AppendChild(new Body());

            if (coverJpeg is not null)
            {
                var (w, h) = FitWithinBox(coverJpeg, FullPageImageWidthEmu, FullPageImageHeightEmu);
                body.AppendChild(CenteredImageParagraph(mainPart, coverJpeg, w, h));
                body.AppendChild(PageBreakParagraph());
            }

            body.AppendChild(TitleParagraph(string.IsNullOrWhiteSpace(plan.Path.Title) ? "Path" : plan.Path.Title));

            for (int i = 0; i < plan.Nodes.Count; i++)
            {
                var node = plan.Nodes[i];
                body.AppendChild(PageBreakParagraph());
                body.AppendChild(CenteredHeadingParagraph(string.IsNullOrWhiteSpace(node.Title) ? "(untitled)" : node.Title));

                if (i < captures.Count && captures[i].Jpeg is { } cap)
                {
                    long box = captures[i].Manual ? HalfPageImageEmu : NodeCaptureEmu;
                    var (w, h) = FitWithinBox(cap, box, box);
                    body.AppendChild(CenteredImageParagraph(mainPart, cap, w, h));
                }

                body.AppendChild(BodyParagraph(node.Description ?? ""));
                body.AppendChild(EmptyLineParagraph());
                body.AppendChild(BodyParagraph(node.Info ?? ""));

                // A crop that fails is dropped after the top-five cut, as before.
                var images = plan.NodeImageFiles[i].Select(cropToJpeg).Where(j => j is not null).Select(j => j!).ToList();
                if (images.Count > 0) body.AppendChild(ImageRowTable(mainPart, images));

                foreach (var pin in plan.PinsByNode[i])
                {
                    body.AppendChild(PageBreakParagraph());
                    AppendPinPage(body, mainPart, pin, plan, cropToJpeg);
                }
            }

            if (plan.Orphans.Count > 0)
            {
                body.AppendChild(PageBreakParagraph());
                body.AppendChild(TitleParagraph("Appendix"));
                foreach (var pin in plan.Orphans)
                {
                    body.AppendChild(PageBreakParagraph());
                    AppendPinPage(body, mainPart, pin, plan, cropToJpeg);
                }
            }

            foreach (var (area, files) in plan.TlPages)
            {
                var images = files.Select(cropToJpeg).Where(j => j is not null).Select(j => j!).ToList();
                if (images.Count == 0) continue;
                body.AppendChild(PageBreakParagraph());
                body.AppendChild(CenteredHeadingParagraph(string.IsNullOrWhiteSpace(area.Title) ? "(untitled area)" : area.Title));
                body.AppendChild(ImageGridTable(mainPart, images));
            }

            mainPart.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>A pin appendix page (cs:2568-2597). The caller adds the page break before it.</summary>
    private void AppendPinPage(Body body, MainDocumentPart mainPart, Models.LocationData pin, ExportPlan plan, Func<string, byte[]?> cropToJpeg)
    {
        body.AppendChild(CenteredHeadingParagraph(string.IsNullOrWhiteSpace(pin.Title) ? "(untitled)" : pin.Title));
        if (plan.FirstImage(pin.ID) is { } file && cropToJpeg(file) is { } square)
            body.AppendChild(CenteredImageParagraph(mainPart, square, HalfPageImageEmu, HalfPageImageEmu));
        string gps = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.000000}, {1:0.000000}", pin.Latitude, pin.Longitude);
        body.AppendChild(CenteredBodyParagraph((string.IsNullOrWhiteSpace(pin.Year) ? "" : "Year: " + pin.Year + "    ") + "GPS: " + gps));
        body.AppendChild(BodyParagraph(pin.Description ?? ""));
        body.AppendChild(EmptyLineParagraph());
        body.AppendChild(BodyParagraph(pin.Info ?? ""));
    }

    /// <summary>Scales an image to fit a box, aspect kept; the box itself if it can't be decoded (cs:2965-2987).</summary>
    public static (long W, long H) FitWithinBox(byte[] jpeg, long boxW, long boxH)
    {
        try
        {
            using var ms = new MemoryStream(jpeg);
            var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            double pw = frame.PixelWidth, ph = frame.PixelHeight;
            if (pw <= 0 || ph <= 0) return (boxW, boxH);
            double scale = Math.Min(boxW / pw, boxH / ph);
            return (Math.Max(1, (long)Math.Round(pw * scale)), Math.Max(1, (long)Math.Round(ph * scale)));
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException)
        {
            return (boxW, boxH);
        }
    }

    /// <summary>Removes characters XML 1.0 cannot contain (control characters, lone surrogates).</summary>
    public static string XmlSafe(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                sb.Append(c).Append(text[++i]);
            }
            else if (c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD))
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    // ── Paragraph and table builders (cs:3260-3480), unchanged ──────────────

    private static Paragraph TitleParagraph(string text)
    {
        var run = new Run(new Text(XmlSafe(text)) { Space = SpaceProcessingModeValues.Preserve })
        {
            RunProperties = new RunProperties(new Bold(), new RunFonts { Ascii = "Arial", HighAnsi = "Arial" }, new FontSize { Val = "32" })
        };
        return new Paragraph(new ParagraphProperties(new Justification { Val = JustificationValues.Center }, new SpacingBetweenLines { After = "360" }), run);
    }

    private static Paragraph BodyParagraph(string text) =>
        new(new ParagraphProperties(new SpacingBetweenLines { After = "120" }), MultilineRun(text));

    private static Paragraph CenteredHeadingParagraph(string text)
    {
        var run = new Run(new Text(XmlSafe(text)) { Space = SpaceProcessingModeValues.Preserve })
        {
            RunProperties = new RunProperties(new Bold(), new Underline { Val = UnderlineValues.Single },
                new RunFonts { Ascii = "Arial", HighAnsi = "Arial" }, new FontSize { Val = "28" })
        };
        return new Paragraph(new ParagraphProperties(new Justification { Val = JustificationValues.Center },
            new SpacingBetweenLines { Before = "240", After = "160" }), run);
    }

    private static Paragraph CenteredBodyParagraph(string text) =>
        new(new ParagraphProperties(new Justification { Val = JustificationValues.Center }, new SpacingBetweenLines { After = "120" }), MultilineRun(text));

    /// <summary>A paragraph holding one plain break: videoMap's "empty line" (it renders a little taller than one line).</summary>
    private static Paragraph EmptyLineParagraph() => new(new Run(new Break()));

    /// <summary>A page break; its paragraph mark lands at the top of the next page as a blank line, as before.</summary>
    private static Paragraph PageBreakParagraph() => new(new Run(new Break { Type = BreakValues.Page }));

    /// <summary>Arial 11 pt; each line break in the text becomes a w:br.</summary>
    private static Run MultilineRun(string text)
    {
        var run = new Run { RunProperties = new RunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial" }, new FontSize { Val = "22" }) };
        var lines = XmlSafe(text).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) run.Append(new Break());
            run.Append(new Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
        }
        return run;
    }

    private Paragraph CenteredImageParagraph(MainDocumentPart mainPart, byte[] jpeg, long w, long h) =>
        new(new ParagraphProperties(new Justification { Val = JustificationValues.Center }, new SpacingBetweenLines { After = "160" }),
            new Run(SizedImageDrawing(mainPart, jpeg, ++_picSeq, w, h)));

    private static TableProperties BorderlessCentred() => new(
        new TableJustification { Val = TableRowAlignmentValues.Center },
        new TableBorders(
            new TopBorder { Val = BorderValues.None },
            new BottomBorder { Val = BorderValues.None },
            new LeftBorder { Val = BorderValues.None },
            new RightBorder { Val = BorderValues.None },
            new InsideHorizontalBorder { Val = BorderValues.None },
            new InsideVerticalBorder { Val = BorderValues.None }),
        new TableLayout { Type = TableLayoutValues.Fixed });

    private static TableCellProperties CellProps(string verticalMargin) => new(
        new TableCellWidth { Type = TableWidthUnitValues.Dxa, Width = CellWidthTwips.ToString() },
        new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center },
        new TableCellMargin(
            new TopMargin { Type = TableWidthUnitValues.Dxa, Width = verticalMargin },
            new BottomMargin { Type = TableWidthUnitValues.Dxa, Width = verticalMargin },
            new LeftMargin { Type = TableWidthUnitValues.Dxa, Width = "0" },
            new RightMargin { Type = TableWidthUnitValues.Dxa, Width = "0" }));

    private Paragraph CellImage(MainDocumentPart mainPart, byte[] jpeg) =>
        new(new ParagraphProperties(new Justification { Val = JustificationValues.Center }),
            new Run(SizedImageDrawing(mainPart, jpeg, ++_picSeq, ThreeCmEmu, ThreeCmEmu)));

    /// <summary>One centred borderless row of 3 cm squares (cs:3369-3414).</summary>
    private Table ImageRowTable(MainDocumentPart mainPart, List<byte[]> images)
    {
        var grid = new TableGrid();
        foreach (var _ in images) grid.Append(new GridColumn { Width = CellWidthTwips.ToString() });
        var row = new TableRow();
        foreach (var img in images) row.Append(new TableCell(CellProps("0"), CellImage(mainPart, img)));
        return new Table(BorderlessCentred(), grid, row);
    }

    /// <summary>A TL page grid: min(count, 5) columns, rows as needed, the last row padded (cs:3420-3480).</summary>
    private Table ImageGridTable(MainDocumentPart mainPart, List<byte[]> images)
    {
        int columns = Math.Min(Math.Max(images.Count, 1), ExportPlan.MaxImagesPerRow);
        var grid = new TableGrid();
        for (int c = 0; c < columns; c++) grid.Append(new GridColumn { Width = CellWidthTwips.ToString() });
        var table = new Table(BorderlessCentred(), grid);
        for (int start = 0; start < images.Count; start += columns)
        {
            var row = new TableRow();
            for (int c = 0; c < columns; c++)
            {
                int idx = start + c;
                row.Append(idx < images.Count
                    ? new TableCell(CellProps("60"), CellImage(mainPart, images[idx]))
                    : new TableCell(CellProps("60"), new Paragraph(new ParagraphProperties(new Justification { Val = JustificationValues.Center }))));
            }
            table.Append(row);
        }
        return table;
    }

    /// <summary>An inline JPEG sized in EMU (cs:3487-3534).</summary>
    private static Drawing SizedImageDrawing(MainDocumentPart mainPart, byte[] jpeg, long id, long w, long h)
    {
        var imagePart = mainPart.AddImagePart(ImagePartType.Jpeg);
        using (var ms = new MemoryStream(jpeg)) imagePart.FeedData(ms);
        string relId = mainPart.GetIdOfPart(imagePart);
        uint docPrId = (uint)id;
        var inline = new DW.Inline(
            new DW.Extent { Cx = w, Cy = h },
            new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
            new DW.DocProperties { Id = docPrId, Name = "Image" + id },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(
                        new PIC.NonVisualDrawingProperties { Id = docPrId, Name = "Image" + id + ".jpg" },
                        new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(
                        new A.Transform2D(new A.Offset { X = 0L, Y = 0L }, new A.Extents { Cx = w, Cy = h }),
                        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        {
            DistanceFromTop = 0U,
            DistanceFromBottom = 0U,
            DistanceFromLeft = 0U,
            DistanceFromRight = 0U
        };
        return new Drawing(inline);
    }
}
