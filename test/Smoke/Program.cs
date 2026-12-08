// Smoke test: SkiaSharp 3.119.4's managed bindings with the library built here (copied over the package's own, which
// would fail it): a PDF's streams deflated at zlib's fastest level when the metadata names none (their zlib header
// 78 01), at the level it names otherwise (in the encoding quality: 10101 is level 9, 78 DA), a run of text with its
// clusters written as the PDF backend writes it, documents written on several threads at once, a structure tree given
// to a document (a tagged PDF) before its first page or after its pages, and a raster drawing.
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

bool ok = Deflated(101, 0x01) & Deflated(10101, 0xDA) & Deflated(7101, 0x9C) & Clusters() & AtOnce() & Tagged() & Deferred();

// A page written with the encoding quality given: every deflated stream's second byte the one expected
static bool Deflated(int quality, byte expected)
{
    var stream = new SKDynamicMemoryWStream();
    using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = "Smoke test", Producer = "Smoke test", EncodingQuality = quality }))
    {
        var canvas = document.BeginPage(300, 200);
        using var paint = new SKPaint { Color = SKColors.Navy, IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default, 14);
        for (int line = 0; line < 8; line++) canvas.DrawText($"Line {line} of a page written by the library", 20, 30 + 18 * line, font, paint);
        canvas.DrawRect(200, 20, 60, 40, paint);
        canvas.DrawCircle(230, 120, 30, paint);
        document.EndPage();
        document.Close();
    }
    byte[] pdf;
    using (var data = stream.DetachAsData()) pdf = data.ToArray();
    int deflated = 0, right = 0;
    var text = Encoding.Latin1.GetString(pdf);
    for (int at = text.IndexOf("/FlateDecode", StringComparison.Ordinal); at >= 0; at = text.IndexOf("/FlateDecode", at + 1, StringComparison.Ordinal))
    {
        int body = text.IndexOf("stream\n", at, StringComparison.Ordinal);
        if (body < 0) break;
        body += "stream\n".Length;
        deflated++;
        if (pdf[body] == 0x78 && pdf[body + 1] == expected) right++;
        else Console.WriteLine($"quality {quality}: a stream's zlib header {pdf[body]:X2} {pdf[body + 1]:X2}, not 78 {expected:X2}");
    }
    Console.WriteLine($"quality {quality}: {pdf.Length} bytes, {deflated} streams deflated, {right} with 78 {expected:X2}");
    return deflated > 0 && right == deflated;
}

// A run whose text is given with its clusters, "b" drawn as two glyphs: the PDF says what that cluster's glyphs read
// (/ActualText, the cluster's own text up to the next cluster's), and nothing for the other characters.
static bool Clusters()
{
    using var font = new SKFont(SKTypeface.Default, 14);
    var glyphs = font.GetGlyphs("abc");
    if (glyphs.Length != 3 || glyphs[0] == 0 || glyphs[1] == 0 || glyphs[2] == 0)
    {
        Console.WriteLine("clusters: no font with these letters here, not checked");
        return true;
    }
    var stream = new SKDynamicMemoryWStream();
    using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = "Smoke test", Producer = "Smoke test", EncodingQuality = 1101 }))
    {
        var canvas = document.BeginPage(300, 200);
        using var paint = new SKPaint { Color = SKColors.Navy, IsAntialias = true };
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedTextRun(font, 4, 3, null);
        ushort[] ids = [glyphs[0], glyphs[1], glyphs[1], glyphs[2]];
        uint[] clusters = [0, 1, 1, 2];
        for (int i = 0; i < 4; i++)
        {
            run.Glyphs[i] = ids[i];
            run.Positions[i] = new SKPoint(20 + 10 * i, 30);
            run.Clusters[i] = clusters[i];
        }
        Encoding.ASCII.GetBytes("abc", run.Text);
        using (var blob = builder.Build()) canvas.DrawText(blob, 0, 0, paint);
        document.EndPage();
        document.Close();
    }
    byte[] pdf;
    using (var data = stream.DetachAsData()) pdf = data.ToArray();
    var text = Encoding.Latin1.GetString(pdf);
    int spans = 0;
    for (int at = text.IndexOf("/ActualText", StringComparison.Ordinal); at >= 0; at = text.IndexOf("/ActualText", at + 1, StringComparison.Ordinal)) spans++;
    bool right = spans == 1 && text.Contains("/ActualText (b)", StringComparison.Ordinal);
    Console.WriteLine($"clusters: {spans} /ActualText span(s){(right ? ", the cluster's text" : "")}");
    if (!right) Console.WriteLine(text[Math.Max(0, text.IndexOf("BT", StringComparison.Ordinal))..][..Math.Min(400, text.Length - text.IndexOf("BT", StringComparison.Ordinal))]);
    return right;
}

// Documents written on eight threads at once (their text sharing the glyph cache and its locks): each the same bytes as
// one written alone. On 32-bit Windows some come out otherwise, each its own way, with SkiaSharp's own library too (a
// race of the library's there, seen 2026-11-02, 20 to 38 of 160): counted, not failed. 32-bit ARM runs under QEMU in CI,
// whose emulator aborts on threads there (an assertion of its own, with the stock library too): not run.
static bool AtOnce()
{
    var architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
    if (architecture == System.Runtime.InteropServices.Architecture.Arm)
    {
        Console.WriteLine("at once: not run on 32-bit ARM (QEMU's emulator aborts on threads)");
        return true;
    }
    static byte[] Write()
    {
        var stream = new SKDynamicMemoryWStream();
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = "Smoke test", Producer = "Smoke test", EncodingQuality = 2101 }))
        {
            for (int page = 0; page < 3; page++)
            {
                var canvas = document.BeginPage(300, 400);
                using var paint = new SKPaint { Color = SKColors.Navy, IsAntialias = true };
                using var font = new SKFont(SKTypeface.Default, 11);
                for (int line = 0; line < 30; line++) canvas.DrawText($"Page {page}, line {line}: the quick brown fox jumps", 10, 12 + 12 * line, font, paint);
                document.EndPage();
            }
            document.Close();
        }
        using var data = stream.DetachAsData();
        return data.ToArray();
    }
    var alone = Write();
    int differ = 0;
    var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
    {
        for (int i = 0; i < 20; i++) if (!Write().AsSpan().SequenceEqual(alone)) Interlocked.Increment(ref differ);
    })).ToList();
    threads.ForEach(t => t.Start());
    threads.ForEach(t => t.Join());
    bool known = architecture == System.Runtime.InteropServices.Architecture.X86;
    Console.WriteLine($"at once: 160 documents on 8 threads, {differ} unlike the one written alone{(known && differ > 0 ? " (32-bit Windows: the library's own race, not failed)" : "")}");
    return differ == 0 || known;
}

// A structure tree given to a document before its first page (sk_document_pdf_set_structure_element_tree): its
// elements, their alternative text, language and attributes in the PDF, the text, the rectangle and the line drawn while
// a node ID is set marked as that element's (a path and a line as the text is), nothing marked after the ID is set back
// to 0, and no second tree, nor one after the first page. A document drawn with node IDs and no tree is the bytes of one
// drawn without them.
// A text where the machine has a font with its letters; else (Alpine's containers have no font at all) a box where the
// text would be, so that what the structure checks look for, a marked run of the paragraph, is still written.
static bool TextOrBox(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint)
{
    var glyphs = font.GetGlyphs(text);
    if (glyphs.Length > 0 && glyphs.All(g => g != 0))
    {
        canvas.DrawText(text, x, y, font, paint);
        return true;
    }
    canvas.DrawRect(x, y - 10, 7 * text.Length, 10, paint);
    return false;
}

static bool Tagged()
{
    var strings = new List<IntPtr>();
    IntPtr Utf8(string? text)
    {
        if (text is null) return IntPtr.Zero;
        var at = Marshal.StringToCoTaskMemUTF8(text);
        strings.Add(at);
        return at;
    }
    var headers = Marshal.AllocCoTaskMem(sizeof(int));
    Marshal.WriteInt32(headers, 2);
    try
    {
        StructureElement[] elements =
        [
            new() { NodeId = 1, Parent = -1, Type = Utf8("Document"), Lang = Utf8("en") },
            new() { NodeId = 2, Parent = 0, Type = Utf8("P"), FirstAttribute = 0, AttributeCount = 1 },
            new() { NodeId = 3, Parent = 0, Type = Utf8("Figure"), Alt = Utf8("A box"), FirstAttribute = 1, AttributeCount = 2 },
        ];
        StructureAttribute[] attributes =
        [
            new() { Owner = Utf8("Layout"), Name = Utf8("Placement"), Kind = 2, NameValue = Utf8("Block") },
            new() { Owner = Utf8("Table"), Name = Utf8("RowSpan"), Kind = 0, Int = 1 },
            new() { Owner = Utf8("Table"), Name = Utf8("Headers"), Kind = 4, NodeIds = headers, Count = 1 },
        ];
        static void NodeId(SKCanvas canvas, int id)
        {
            using var data = SKData.CreateCopy(BitConverter.GetBytes(id));
            canvas.DrawAnnotation(SKRect.Empty, "PDF_Node_Key", data);
        }
        bool asText = true;
        byte[] Write(bool tree, bool ids, out bool given, out bool second, out bool late)
        {
            given = second = late = false;
            var stream = new SKDynamicMemoryWStream();
            using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = "Smoke test", Producer = "Smoke test", EncodingQuality = 1101 }))
            {
                if (tree)
                {
                    given = sk_document_pdf_set_structure_element_tree(document.Handle, elements, (nuint)elements.Length, attributes, (nuint)attributes.Length);
                    second = sk_document_pdf_set_structure_element_tree(document.Handle, elements, (nuint)elements.Length, attributes, (nuint)attributes.Length);
                }
                var canvas = document.BeginPage(300, 200);
                late = tree && sk_document_pdf_set_structure_element_tree(document.Handle, elements, (nuint)elements.Length, attributes, (nuint)attributes.Length);
                using var paint = new SKPaint { Color = SKColors.Navy, IsAntialias = true };
                using var font = new SKFont(SKTypeface.Default, 14);
                if (ids) NodeId(canvas, 2);
                asText = TextOrBox(canvas, "A paragraph", 20, 30, font, paint);
                if (ids) NodeId(canvas, 3);
                canvas.DrawRect(200, 20, 60, 40, paint);
                canvas.DrawLine(20, 100, 120, 100, paint);
                if (ids) NodeId(canvas, 0);
                canvas.DrawCircle(230, 120, 30, paint);
                document.EndPage();
                document.Close();
            }
            using var data = stream.DetachAsData();
            return data.ToArray();
        }
        var tagged = Encoding.Latin1.GetString(Write(true, true, out bool given, out bool second, out bool late));
        // the structure's marked runs, not every BDC: the backend also opens a /Span with /ActualText around a cluster whose
        // glyph does not map back to its text, which a font of Linux's (fontconfig's sans-serif) needs in "A paragraph"
        int marks = System.Text.RegularExpressions.Regex.Matches(tagged, @"/MCID \d+ >>BDC").Count;
        string[] expected = ["/StructTreeRoot", "/MarkInfo", "/S /Document", "/Lang (en)", "/S /P", "/S /Figure", "/Alt (A box)",
            "/Placement /Block", "/RowSpan 1", "/Headers [(node00000002)]", "/MCID 0 >>BDC", "/MCID 2 >>BDC"];
        var missing = expected.Where(e => !tagged.Contains(e, StringComparison.Ordinal)).ToList();
        bool same = Write(false, true, out _, out _, out _).AsSpan().SequenceEqual(Write(false, false, out _, out _, out _));
        var runs = System.Text.RegularExpressions.Regex.Matches(tagged, @"/[A-Za-z]+ ?(<<[^>]*>>)? ?BDC").Select(m => m.Value.Length > 60 ? m.Value[..60] + "..." : m.Value);
        Console.WriteLine($"tagged: BDC {string.Join(", ", runs)}");
        Console.WriteLine($"tagged: tree given {given}, a second {second}, after the first page {late}, {marks} marked runs" +
            (asText ? "" : " (no font here: the paragraph drawn as a box)") +
            $"{(missing.Count > 0 ? ", missing " + string.Join(" ", missing) : "")}; node IDs without a tree {(same ? "change nothing" : "CHANGE THE BYTES")}");
        return given && !second && !late && marks == 3 && missing.Count == 0 && same;
    }
    finally
    {
        strings.ForEach(Marshal.FreeCoTaskMem);
        Marshal.FreeCoTaskMem(headers);
    }
}

// A structure tree deferred (sk_document_pdf_defer_structure_element_tree) and given after the pages: content drawn with
// a node ID before the tree came is marked, then joined to the element of that ID, its own or one of its additional IDs,
// or to the root for an ID no element has; no second deferral, nor one after the first page, no second tree, none after
// the document closed. A deferred document closed without its tree has its content marked and no structure, and a tree
// naming an ID twice is refused.
static bool Deferred()
{
    var strings = new List<IntPtr>();
    IntPtr Utf8(string text)
    {
        var at = Marshal.StringToCoTaskMemUTF8(text);
        strings.Add(at);
        return at;
    }
    var more = Marshal.AllocCoTaskMem(2 * sizeof(int));
    Marshal.WriteInt32(more, 0, 4);
    Marshal.WriteInt32(more, sizeof(int), 5);
    try
    {
        StructureElement[] elements =
        [
            new() { NodeId = 1, Parent = -1, Type = Utf8("Document") },
            new() { NodeId = 2, Parent = 0, Type = Utf8("P"), AdditionalNodeIds = more, AdditionalNodeIdCount = 2 },
            new() { NodeId = 3, Parent = 0, Type = Utf8("Figure"), Alt = Utf8("A box") },
        ];
        StructureElement[] twice =
        [
            new() { NodeId = 1, Parent = -1, Type = Utf8("Document") },
            new() { NodeId = 2, Parent = 0, Type = Utf8("P"), AdditionalNodeIds = more, AdditionalNodeIdCount = 2 },
            new() { NodeId = 4, Parent = 0, Type = Utf8("Figure") },
        ];
        StructureAttribute[] none = [];
        static void NodeId(SKCanvas canvas, int id)
        {
            using var data = SKData.CreateCopy(BitConverter.GetBytes(id));
            canvas.DrawAnnotation(SKRect.Empty, "PDF_Node_Key", data);
        }
        bool deferred = false, again = false, onPage = false, given = false, second = false, closed = false, refused = true;
        string Write(bool tree)
        {
            var stream = new SKDynamicMemoryWStream();
            using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = "Smoke test", Producer = "Smoke test", EncodingQuality = 1101 }))
            {
                deferred = sk_document_pdf_defer_structure_element_tree(document.Handle);
                again = sk_document_pdf_defer_structure_element_tree(document.Handle);
                using var paint = new SKPaint { Color = SKColors.Navy, IsAntialias = true };
                using var font = new SKFont(SKTypeface.Default, 14);
                var canvas = document.BeginPage(300, 200);
                onPage = sk_document_pdf_defer_structure_element_tree(document.Handle);
                NodeId(canvas, 4);
                TextOrBox(canvas, "A paragraph", 20, 30, font, paint);
                NodeId(canvas, 3);
                canvas.DrawRect(200, 20, 60, 40, paint);
                NodeId(canvas, 99);
                canvas.DrawLine(20, 100, 120, 100, paint);
                NodeId(canvas, 0);
                canvas.DrawCircle(230, 120, 30, paint);
                document.EndPage();
                canvas = document.BeginPage(300, 200);
                NodeId(canvas, 5);
                TextOrBox(canvas, "Its second page", 20, 30, font, paint);
                document.EndPage();
                if (tree)
                {
                    given = sk_document_pdf_set_structure_element_tree(document.Handle, elements, (nuint)elements.Length, none, 0);
                    second = sk_document_pdf_set_structure_element_tree(document.Handle, elements, (nuint)elements.Length, none, 0);
                }
                document.Close();
                closed = tree && sk_document_pdf_set_structure_element_tree(document.Handle, elements, (nuint)elements.Length, none, 0);
            }
            using (var document = SKDocument.CreatePdf(new SKDynamicMemoryWStream()))
            {
                refused = !sk_document_pdf_set_structure_element_tree(document.Handle, twice, (nuint)twice.Length, none, 0);
                document.Close();
            }
            using var data = stream.DetachAsData();
            return Encoding.Latin1.GetString(data.ToArray());
        }
        static int Count(string text, string what)
        {
            int n = 0;
            for (int at = text.IndexOf(what, StringComparison.Ordinal); at >= 0; at = text.IndexOf(what, at + 1, StringComparison.Ordinal)) n++;
            return n;
        }
        // (the object holding a text, from its "obj" to its "endobj")
        static string Holding(string pdf, string what)
        {
            int at = pdf.IndexOf(what, StringComparison.Ordinal);
            if (at < 0) return "";
            int start = pdf.LastIndexOf(" obj", at, StringComparison.Ordinal), end = pdf.IndexOf("endobj", at, StringComparison.Ordinal);
            return start < 0 || end < 0 ? "" : pdf[start..end];
        }
        var tagged = Write(true);
        string paragraph = Holding(tagged, "/S /P"), figure = Holding(tagged, "/S /Figure"), root = Holding(tagged, "/S /Document");
        bool joined = Count(tagged, ">>BDC") == 4 && Count(tagged, "/Type /MCR") == 4 && Count(paragraph, "/Type /MCR") == 2
            && Count(figure, "/Type /MCR") == 1 && root.Contains("/MCID 2", StringComparison.Ordinal) && tagged.Contains("/StructTreeRoot", StringComparison.Ordinal);
        var untold = Write(false);
        bool bare = Count(untold, ">>BDC") == 4 && !untold.Contains("/StructTreeRoot", StringComparison.Ordinal);
        Console.WriteLine($"deferred: deferral {deferred}, a second {again}, on a page {onPage}; tree after the pages {given}, a second {second}, " +
            $"after closing {closed}; marks joined to their elements {joined}; closed without a tree marked and bare {bare}; an ID twice refused {refused}");
        return deferred && !again && !onPage && given && !second && !closed && joined && bare && refused;
    }
    finally
    {
        strings.ForEach(Marshal.FreeCoTaskMem);
        Marshal.FreeCoTaskMem(more);
    }
}

[DllImport("libSkiaSharp")]
[return: MarshalAs(UnmanagedType.I1)]
static extern bool sk_document_pdf_set_structure_element_tree(IntPtr document, StructureElement[] elements, nuint elementCount,
    StructureAttribute[] attributes, nuint attributeCount);

[DllImport("libSkiaSharp")]
[return: MarshalAs(UnmanagedType.I1)]
static extern bool sk_document_pdf_defer_structure_element_tree(IntPtr document);

using var bitmap = new SKBitmap(64, 64);
using (var canvas = new SKCanvas(bitmap))
{
    canvas.Clear(SKColors.White);
    using var paint = new SKPaint { Color = SKColors.Navy };
    canvas.DrawCircle(32, 32, 20, paint);
}
var centre = bitmap.GetPixel(32, 32);
Console.WriteLine($"Raster: the centre pixel is {centre}");

ok &= centre == SKColors.Navy;
Console.WriteLine(ok ? "OK" : "FAILED");
return ok ? 0 : 1;

// sk_document_pdf_structure_element_t and sk_document_pdf_attribute_t (include/c/sk_types.h)
[StructLayout(LayoutKind.Sequential)]
struct StructureElement
{
    public int NodeId, Parent;
    public IntPtr Type, Alt, Lang;
    public nuint FirstAttribute, AttributeCount;
    public IntPtr AdditionalNodeIds;
    public nuint AdditionalNodeIdCount;
}

[StructLayout(LayoutKind.Sequential)]
struct StructureAttribute
{
    public IntPtr Owner, Name;
    public int Kind, Int;
    public float Float;
    public IntPtr NameValue, Floats, NodeIds;
    public nuint Count;
}
