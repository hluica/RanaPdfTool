using System.Runtime.CompilerServices;

using iText.IO.Source;
using iText.Kernel.Exceptions;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Util;

namespace RanaPdfTool.Extraction;

/// <summary>One image painted by a page content stream, in painting order.</summary>
internal sealed record ImageOccurrence(PdfStream Stream, PdfResources Resources, bool IsInline, string ResourceName);

internal sealed class PageWalkResult
{
    public List<ImageOccurrence> Images { get; } = [];

    public List<string> Warnings { get; } = [];
}

/// <summary>
/// Walks a page's content stream (and recursively its Form XObjects) in painting order.
/// Deduplicates the same Image XObject within one page, skips ImageMask, never enumerates
/// unused resources, and exports every inline image occurrence.
/// </summary>
internal static class ImageContentWalker
{
    public static PageWalkResult Walk(PdfPage page, int pageNumber, CancellationToken cancellationToken)
    {
        var result = new PageWalkResult();
        byte[] content = page.GetContentBytes() ?? [];
        if (content.Length == 0)
            return result;

        PdfResources resources = page.GetResources() ?? new PdfResources();
        var state = new WalkState(result, pageNumber, cancellationToken);
        state.Process(content, resources);
        return result;
    }

    private sealed class WalkState(PageWalkResult result, int pageNumber, CancellationToken cancellationToken)
    {
        private readonly HashSet<string> _seenIndirectImages = new(StringComparer.Ordinal);
        private readonly HashSet<PdfStream> _seenDirectImages = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<string> _formStack = new(StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<string, PdfName> EntryAbbreviations =
            new Dictionary<string, PdfName>(StringComparer.Ordinal)
            {
                ["BPC"] = PdfName.BitsPerComponent,
                ["CS"] = PdfName.ColorSpace,
                ["D"] = PdfName.Decode,
                ["DP"] = PdfName.DecodeParms,
                ["F"] = PdfName.Filter,
                ["H"] = PdfName.Height,
                ["IM"] = PdfName.ImageMask,
                ["I"] = PdfName.Interpolate,
                ["W"] = PdfName.Width,
            };

        private static readonly IReadOnlyDictionary<string, PdfName> ColorSpaceAbbreviations =
            new Dictionary<string, PdfName>(StringComparer.Ordinal)
            {
                ["G"] = PdfName.DeviceGray,
                ["RGB"] = PdfName.DeviceRGB,
                ["CMYK"] = PdfName.DeviceCMYK,
                ["I"] = PdfName.Indexed,
            };

        private static readonly IReadOnlyDictionary<string, PdfName> FilterAbbreviations =
            new Dictionary<string, PdfName>(StringComparer.Ordinal)
            {
                ["AHx"] = PdfName.ASCIIHexDecode,
                ["A85"] = PdfName.ASCII85Decode,
                ["LZW"] = PdfName.LZWDecode,
                ["Fl"] = PdfName.FlateDecode,
                ["RL"] = PdfName.RunLengthDecode,
                ["CCF"] = PdfName.CCITTFaxDecode,
                ["DCT"] = PdfName.DCTDecode,
            };

        public void Process(byte[] content, PdfResources resources)
        {
                var tokenizer = new PdfTokenizer(
                    new RandomAccessFileOrArray(new RandomAccessSourceFactory().CreateSource(content)));
            try
            {
                var parser = new PdfCanvasParser(tokenizer, resources);
                var operands = new List<PdfObject>(16);
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PdfObject? pdfObject = parser.ReadObject();
                    if (pdfObject == null)
                        break;

                    if (tokenizer.GetTokenType() != PdfTokenizer.TokenType.Other || pdfObject is not PdfLiteral literal)
                    {
                        operands.Add(pdfObject);
                        continue;
                    }

                    string operation = literal.ToString();
                    if (operation == "BI")
                    {
                        long afterBi = tokenizer.GetPosition();
                        PdfStream inline = ParseInlineImage(parser, tokenizer, resources, afterBi);
                        AddImage(inline, resources, isInline: true, resourceName: string.Empty);
                    }
                    else if (operation == "Do" && operands.Count >= 1 && operands[^1] is PdfName name)
                    {
                        HandleDo(name, resources);
                    }
                    operands.Clear();
                }
            }
            finally
            {
                try { tokenizer.Close(); } catch { /* closing an in-memory tokenizer cannot fail meaningfully */ }
            }
        }

        /// <summary>
        /// Parses BI...ID...EI directly. iText's unfiltered inline-image helper discards the first
        /// image byte when it happens to be whitespace; exact-length reading avoids that corruption.
        /// Filtered or unusual color spaces fall back to iText's own parser from the position after BI.
        /// </summary>
        private static PdfStream ParseInlineImage(
            PdfCanvasParser parser,
            PdfTokenizer tokenizer,
            PdfResources resources,
            long positionAfterBi)
        {
            var dictionary = new PdfDictionary();
            while (true)
            {
                PdfObject? keyObject = parser.ReadObject();
                if (keyObject == null)
                    throw new PdfException("End of content stream reached inside an inline image dictionary.");
                if (keyObject is PdfLiteral idLiteral && idLiteral.ToString() == "ID")
                    break;
                if (keyObject is not PdfName key)
                    throw new PdfException("Inline image dictionary key is not a name.");
                PdfObject? value = parser.ReadObject();
                if (value == null)
                    throw new PdfException("End of content stream reached inside an inline image dictionary.");

                string name = key.GetValue();
                PdfName mappedKey = EntryAbbreviations.TryGetValue(name, out PdfName? abbreviation) ? abbreviation : key;
                dictionary.Put(mappedKey, MapInlineValue(mappedKey, value));
            }

            int width = dictionary.GetAsNumber(PdfName.Width)?.IntValue() ?? 0;
            int height = dictionary.GetAsNumber(PdfName.Height)?.IntValue() ?? 0;
            int bpc = dictionary.GetAsNumber(PdfName.BitsPerComponent)?.IntValue() ?? 1;
            bool hasFilter = dictionary.Get(PdfName.Filter) is { } filter && !filter.IsNull();
            bool knownComponents = TryGetComponents(dictionary.Get(PdfName.ColorSpace), resources, 0, out int components);
            if (hasFilter || !knownComponents || width <= 0 || height <= 0 || bpc is not (1 or 2 or 4 or 8 or 16))
            {
                tokenizer.Seek(positionAfterBi);
                return InlineImageParsingUtils.Parse(parser, resources.GetResource(PdfName.ColorSpace));
            }

            if (PdfTokenizer.IsWhitespace(tokenizer.Peek()))
                _ = tokenizer.Read();

            long rowBytes = ((long)width * components * bpc + 7) / 8;
            long length = rowBytes * height;
            if (length < 0 || length > 256L * 1024 * 1024)
                throw new PdfException("Inline image is too large or has an invalid length.");

            var data = new byte[length];
            for (int i = 0; i < data.Length; i++)
            {
                int value = tokenizer.Read();
                if (value == -1)
                    throw new PdfException("End of content stream reached before inline image data ended.");
                data[i] = (byte)value;
            }

            PdfObject? end = parser.ReadObject();
            if (end is not PdfLiteral endLiteral || endLiteral.ToString() != "EI")
            {
                PdfObject? second = parser.ReadObject();
                if (second is not PdfLiteral secondLiteral || secondLiteral.ToString() != "EI")
                    throw new PdfException("Inline image data is not followed by the EI operator.");
            }

            var stream = new PdfStream(data);
            stream.PutAll(dictionary);
            return stream;
        }

        private static PdfObject MapInlineValue(PdfName key, PdfObject value)
        {
            if (PdfName.ColorSpace.Equals(key) && value is PdfName colorSpace
                && ColorSpaceAbbreviations.TryGetValue(colorSpace.GetValue(), out PdfName? mappedColorSpace))
            {
                return mappedColorSpace;
            }

            if (PdfName.Filter.Equals(key))
            {
                if (value is PdfName filter
                    && FilterAbbreviations.TryGetValue(filter.GetValue(), out PdfName? mappedFilter))
                {
                    return mappedFilter;
                }

                if (value is PdfArray filters)
                {
                    var mapped = new PdfArray();
                    for (int i = 0; i < filters.Size(); i++)
                    {
                        PdfObject item = filters.Get(i);
                        mapped.Add(item is PdfName filterName
                            && FilterAbbreviations.TryGetValue(filterName.GetValue(), out PdfName? filterValue)
                            ? filterValue
                            : item);
                    }
                    return mapped;
                }
            }

            return value;
        }

        private static bool TryGetComponents(PdfObject? colorSpace, PdfResources resources, int depth, out int components)
        {
            components = 1;
            if (depth > 8)
                return false;
            if (colorSpace == null || colorSpace.IsNull())
                return true;

            if (colorSpace is PdfName name)
            {
                if (PdfName.DeviceGray.Equals(name)) { components = 1; return true; }
                if (PdfName.DeviceRGB.Equals(name)) { components = 3; return true; }
                if (PdfName.DeviceCMYK.Equals(name)) { components = 4; return true; }

                PdfDictionary? named = resources.GetResource(PdfName.ColorSpace);
                PdfObject? mapped = named?.Get(name);
                if (mapped != null && !mapped.IsNull())
                    return TryGetComponents(mapped, resources, depth + 1, out components);
                return false;
            }

            if (colorSpace is not PdfArray array || array.Size() == 0)
                return false;
            PdfName? family = array.GetAsName(0);
            if (PdfName.Indexed.Equals(family) || PdfName.CalGray.Equals(family) || PdfName.Separation.Equals(family))
            {
                components = 1;
                return true;
            }
            if (PdfName.CalRGB.Equals(family) || PdfName.Lab.Equals(family))
            {
                components = 3;
                return true;
            }
            if (PdfName.ICCBased.Equals(family) && array.Size() > 1 && array.Get(1) is PdfStream icc)
            {
                components = icc.GetAsNumber(PdfName.N)?.IntValue() ?? 0;
                return components > 0;
            }
            if (PdfName.DeviceN.Equals(family) && array.Size() > 1 && array.Get(1) is PdfArray names)
            {
                components = names.Size();
                return components > 0;
            }
            return false;
        }

        private void HandleDo(PdfName name, PdfResources resources)
        {
            PdfDictionary? xobjects = resources.GetResource(PdfName.XObject);
            if (xobjects == null)
                return;

            PdfObject? resolved = xobjects.Get(name);
            if (resolved is not PdfStream stream)
                return;

            PdfName? subtype = stream.GetAsName(PdfName.Subtype);
            if (PdfName.Image.Equals(subtype))
            {
                AddImage(stream, resources, isInline: false, resourceName: name.ToString());
            }
            else if (PdfName.Form.Equals(subtype))
            {
                string key = FormKey(stream);
                if (!_formStack.Add(key))
                {
                    result.Warnings.Add($"Page {pageNumber}: circular Form XObject reference detected; skipped recursion.");
                    return;
                }

                try
                {
                    byte[] formContent = stream.GetBytes() ?? [];
                    if (formContent.Length == 0)
                        return;

                    PdfResources formResources = resources;
                    PdfDictionary? formResourceDictionary = stream.GetAsDictionary(PdfName.Resources);
                    if (formResourceDictionary != null)
                        formResources = new PdfResources(formResourceDictionary);

                    Process(formContent, formResources);
                }
                finally
                {
                    _formStack.Remove(key);
                }
            }
        }

        private void AddImage(PdfStream stream, PdfResources resources, bool isInline, string resourceName)
        {
            PdfName? subtype = stream.GetAsName(PdfName.Subtype);
            if (subtype != null && !PdfName.Image.Equals(subtype))
                return;

            if (stream.GetAsBool(PdfName.ImageMask) == true)
                return;

            if (!isInline)
            {
                PdfIndirectReference? reference = stream.GetIndirectReference();
                if (reference != null)
                {
                    string key = reference.GetObjNumber() + "_" + reference.GetGenNumber();
                    if (!_seenIndirectImages.Add(key))
                        return;
                }
                else if (!_seenDirectImages.Add(stream))
                {
                    return;
                }
            }

            result.Images.Add(new ImageOccurrence(stream, resources, isInline, resourceName));
        }

        private static string FormKey(PdfStream stream)
        {
            PdfIndirectReference? reference = stream.GetIndirectReference();
            return reference != null
                ? "R:" + reference.GetObjNumber() + "_" + reference.GetGenNumber()
                : "D:" + RuntimeHelpers.GetHashCode(stream).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
