using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace StickyMemo;

/// <summary>Word, 한글, PowerPoint 파일은 모두 XML을 묶은 zip이라 필요한 부분만 직접 적는다.</summary>
sealed class Package : IDisposable
{
    const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    readonly FileStream _file;
    readonly ZipArchive _zip;

    public Package(string path)
    {
        _file = File.Create(path);
        _zip = new ZipArchive(_file, ZipArchiveMode.Create);
    }

    public void Xml(string name, string xml) => Bytes(name, new UTF8Encoding(false).GetBytes(Head + xml));

    public void Bytes(string name, byte[] data, bool compress = true)
    {
        using var s = _zip.CreateEntry(name, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression).Open();
        s.Write(data);
    }

    public void Dispose() { _zip.Dispose(); _file.Dispose(); }

    /// <summary>XML에 쓸 수 없는 제어 문자를 빼고 특수 문자를 바꾼다.</summary>
    public static string E(string text) => SecurityElement.Escape(string.Concat(text.EnumerateRunes().Where(r => r.Value >= 32 || r.Value == 9)))!;

    /// <summary>메모에서 보이는 크기(px)를 문서에 넣을 크기(pt)로 바꾼다.</summary>
    public static (double W, double H) Fit(PicturePart i, double maxW, double maxH, double scale = 0.94)
    {
        double k = Math.Min(scale, Math.Min(maxW / i.Width, maxH / i.Height));
        return (i.Width * k, i.Height * k);
    }

    public const double PageWidth = 481.9; // A4에서 양쪽 여백 20mm를 뺀 너비(pt)
}

static class Docx
{
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    static string Run(string text, double pt, string color, Span? s = null)
    {
        var body = string.Join("<w:br/>", text.Split('\n').Select(t => t == "" ? "" : $"<w:t xml:space=\"preserve\">{Package.E(t)}</w:t>"));
        return $"<w:r><w:rPr>{(s?.Bold == true ? "<w:b/>" : "")}{(s?.Italic == true ? "<w:i/>" : "")}{(s?.Strike == true ? "<w:strike/>" : "")}<w:color w:val=\"{color}\"/><w:sz w:val=\"{pt * 2:0}\"/><w:szCs w:val=\"{pt * 2:0}\"/>{(s?.Underline == true ? "<w:u w:val=\"single\"/>" : "")}</w:rPr>{body}</w:r>";
    }

    static string Runs(List<Span> spans) => string.Concat(spans.Where(s => s.Text != "").Select(s => Run(s.Text, 11, Exporter.Deep, s)));

    static string P(string props, string runs) => $"<w:p><w:pPr>{props}</w:pPr>{runs}</w:p>";

    public static void Write(ExportDoc doc, string path)
    {
        var body = new StringBuilder();
        var pictures = new List<PicturePart>();
        if (doc.Title != "") body.Append(P("<w:pStyle w:val=\"Title\"/>", $"<w:r><w:t>{Package.E(doc.Title)}</w:t></w:r>"));
        foreach (var part in doc.Parts)
            switch (part)
            {
                case TextPart p: body.Append(P(p.Level > 0 ? $"<w:numPr><w:ilvl w:val=\"{Math.Min(p.Level, 9) - 1}\"/><w:numId w:val=\"1\"/></w:numPr>" : "", Runs(p.Spans))); break;
                case TablePart t:
                    body.Append(P("<w:pStyle w:val=\"Heading1\"/>", $"<w:r><w:t>{Package.E(t.Heading)}</w:t></w:r>"));
                    int all = (int)(Package.PageWidth * 20), first = (int)(Exporter.HeadWidth(t, 11, Package.PageWidth, 16) * 20);
                    body.Append($"<w:tbl><w:tblPr><w:tblW w:w=\"{all}\" w:type=\"dxa\"/><w:tblBorders>{string.Concat(new[] { "top", "left", "bottom", "right", "insideH", "insideV" }.Select(b => $"<w:{b} w:val=\"single\" w:sz=\"6\" w:space=\"0\" w:color=\"{Exporter.Line}\"/>"))}</w:tblBorders><w:tblLayout w:type=\"fixed\"/><w:tblCellMar><w:top w:w=\"60\" w:type=\"dxa\"/><w:left w:w=\"120\" w:type=\"dxa\"/><w:bottom w:w=\"60\" w:type=\"dxa\"/><w:right w:w=\"120\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid><w:gridCol w:w=\"{first}\"/><w:gridCol w:w=\"{all - first}\"/></w:tblGrid>");
                    foreach (var r in t.Rows)
                        body.Append($"<w:tr><w:trPr><w:cantSplit/></w:trPr><w:tc><w:tcPr><w:tcW w:w=\"{first}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{Exporter.Tint}\"/></w:tcPr>{P("", Run(r.Head, 11, Exporter.Accent))}</w:tc><w:tc><w:tcPr><w:tcW w:w=\"{all - first}\" w:type=\"dxa\"/></w:tcPr>{P("", Runs(r.Content))}</w:tc></w:tr>");
                    body.Append("</w:tbl>").Append(P("<w:spacing w:line=\"120\" w:lineRule=\"exact\"/>", "")); // 표 뒤에는 문단이 있어야 한다.
                    break;
                case PicturePart i:
                    pictures.Add(i);
                    int n = pictures.Count;
                    var (w, h) = Package.Fit(i, Package.PageWidth, 640);
                    long cx = (long)(w * 12700), cy = (long)(h * 12700);
                    body.Append(P("<w:spacing w:before=\"120\" w:after=\"120\"/>", $"<w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:docPr id=\"{n}\" name=\"이미지 {n}\" descr=\"{Package.E(i.Description)}\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:nvPicPr><pic:cNvPr id=\"{n}\" name=\"이미지 {n}\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed=\"img{n}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>"));
                    break;
            }
        using var z = new Package(path);
        z.Xml("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"jpg\" ContentType=\"image/jpeg\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/><Override PartName=\"/word/numbering.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml\"/></Types>");
        z.Xml("_rels/.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{R}/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        z.Xml("word/_rels/document.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"styles\" Type=\"{R}/styles\" Target=\"styles.xml\"/><Relationship Id=\"numbering\" Type=\"{R}/numbering\" Target=\"numbering.xml\"/>{string.Concat(pictures.Select((p, i) => $"<Relationship Id=\"img{i + 1}\" Type=\"{R}/image\" Target=\"media/image{i + 1}.{p.Ext}\"/>"))}</Relationships>");
        const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        z.Xml("word/styles.xml", $"<w:styles {W}><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"{Exporter.Font}\" w:hAnsi=\"{Exporter.Font}\" w:eastAsia=\"{Exporter.Font}\" w:cs=\"{Exporter.Font}\"/><w:sz w:val=\"22\"/><w:lang w:val=\"en-US\" w:eastAsia=\"ko-KR\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:autoSpaceDE w:val=\"0\"/><w:autoSpaceDN w:val=\"0\"/><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>"
            + $"<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:spacing w:after=\"160\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"{Exporter.Deep}\"/><w:sz w:val=\"40\"/></w:rPr></w:style><w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:keepNext/><w:spacing w:before=\"240\" w:after=\"80\"/><w:outlineLvl w:val=\"0\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"{Exporter.Accent}\"/><w:sz w:val=\"26\"/></w:rPr></w:style></w:styles>");
        z.Xml("word/numbering.xml", $"<w:numbering {W}><w:abstractNum w:abstractNumId=\"0\"><w:multiLevelType w:val=\"hybridMultilevel\"/>{string.Concat(Enumerable.Range(0, 9).Select(i => $"<w:lvl w:ilvl=\"{i}\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"•\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"{(i + 1) * 340}\" w:hanging=\"260\"/></w:pPr></w:lvl>"))}</w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>");
        z.Xml("word/document.xml", $"<w:document {W} xmlns:r=\"{R}\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><w:body>{body}<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"567\" w:footer=\"567\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
        for (int i = 0; i < pictures.Count; i++) z.Bytes($"word/media/image{i + 1}.{pictures[i].Ext}", pictures[i].Bytes);
    }
}

/// <summary>한글 문서(HWPX, KS X 6101). 길이 단위는 1/100pt이다.</summary>
sealed class Hwpx
{
    const string Ns = "xmlns:ha=\"http://www.hancom.co.kr/hwpml/2011/app\" xmlns:hp=\"http://www.hancom.co.kr/hwpml/2011/paragraph\" xmlns:hs=\"http://www.hancom.co.kr/hwpml/2011/section\" xmlns:hc=\"http://www.hancom.co.kr/hwpml/2011/core\" xmlns:hh=\"http://www.hancom.co.kr/hwpml/2011/head\" xmlns:opf=\"http://www.idpf.org/2007/opf/\"";
    const int Width = (int)(Package.PageWidth * 100);

    readonly List<(double Pt, string Color, bool B, bool I, bool U, bool S)> _chars = new() { (11, Exporter.Deep, false, false, false, false) };
    readonly List<(int Left, int Indent, int Before, int After, int Line, bool Keep)> _paras = new() { (0, 0, 0, 0, 140, false) };
    readonly List<PicturePart> _pictures = new();
    readonly StringBuilder _body = new();
    int _id = 1000;

    public static void Write(ExportDoc doc, string path) => new Hwpx().Build(doc, path);

    static int Index<T>(List<T> list, T value) { int i = list.IndexOf(value); if (i < 0) { list.Add(value); i = list.Count - 1; } return i; }

    string Run(string text, double pt, string color, Span? s = null) =>
        $"<hp:run charPrIDRef=\"{Index(_chars, (pt, color, s?.Bold == true, s?.Italic == true, s?.Underline == true, s?.Strike == true))}\"><hp:t>{string.Join("<hp:lineBreak/>", text.Split('\n').Select(Package.E))}</hp:t></hp:run>";

    string Runs(List<Span> spans) => string.Concat(spans.Where(s => s.Text != "").Select(s => Run(s.Text, 11, Exporter.Deep, s)));

    string P(string runs, int left = 0, int indent = 0, int before = 0, int after = 0, int line = 140, bool keep = false) =>
        $"<hp:p id=\"{_id++}\" paraPrIDRef=\"{Index(_paras, (left, indent, before, after, line, keep))}\" styleIDRef=\"0\" pageBreak=\"0\" columnBreak=\"0\" merged=\"0\">{(runs == "" ? "<hp:run charPrIDRef=\"0\"><hp:t/></hp:run>" : runs)}</hp:p>";

    string Cell(string content, int col, int row, int width, int height, int fill) =>
        $"<hp:tc name=\"\" header=\"0\" hasMargin=\"0\" protect=\"0\" editable=\"0\" dirty=\"0\" borderFillIDRef=\"{fill}\"><hp:subList id=\"\" textDirection=\"HORIZONTAL\" lineWrap=\"BREAK\" vertAlign=\"CENTER\" linkListIDRef=\"0\" linkListNextIDRef=\"0\" textWidth=\"0\" textHeight=\"0\" hasTextRef=\"0\" hasNumRef=\"0\">{content}</hp:subList><hp:cellAddr colAddr=\"{col}\" rowAddr=\"{row}\"/><hp:cellSpan colSpan=\"1\" rowSpan=\"1\"/><hp:cellSz width=\"{width}\" height=\"{height}\"/><hp:cellMargin left=\"600\" right=\"600\" top=\"300\" bottom=\"300\"/></hp:tc>";

    string Table(TablePart t)
    {
        int first = (int)(Exporter.HeadWidth(t, 11, Package.PageWidth, 16) * 100);
        var heights = t.Rows.Select(r => 600 + 1540 * Math.Max(Exporter.Measure(r.Content, 11, (Width - first) / 100.0 - 12).Lines, 1)).ToList();
        var rows = string.Concat(t.Rows.Select((r, i) => $"<hp:tr>{Cell(P(Run(r.Head, 11, Exporter.Accent)), 0, i, first, heights[i], 4)}{Cell(P(Runs(r.Content)), 1, i, Width - first, heights[i], 3)}</hp:tr>"));
        return $"<hp:run charPrIDRef=\"0\"><hp:tbl id=\"{_id++}\" zOrder=\"0\" numberingType=\"TABLE\" textWrap=\"TOP_AND_BOTTOM\" textFlow=\"BOTH_SIDES\" lock=\"0\" dropcapstyle=\"None\" pageBreak=\"CELL\" repeatHeader=\"0\" rowCnt=\"{t.Rows.Count}\" colCnt=\"2\" cellSpacing=\"0\" borderFillIDRef=\"3\" noAdjust=\"0\"><hp:sz width=\"{Width}\" widthRelTo=\"ABSOLUTE\" height=\"{heights.Sum()}\" heightRelTo=\"ABSOLUTE\" protect=\"0\"/><hp:pos treatAsChar=\"0\" affectLSpacing=\"0\" flowWithText=\"1\" allowOverlap=\"0\" holdAnchorAndSO=\"0\" vertRelTo=\"PARA\" horzRelTo=\"COLUMN\" vertAlign=\"TOP\" horzAlign=\"LEFT\" vertOffset=\"0\" horzOffset=\"0\"/><hp:outMargin left=\"0\" right=\"0\" top=\"0\" bottom=\"1200\"/><hp:inMargin left=\"600\" right=\"600\" top=\"300\" bottom=\"300\"/>{rows}</hp:tbl><hp:t/></hp:run>";
    }

    string Picture(PicturePart i)
    {
        _pictures.Add(i);
        var (pw, ph) = Package.Fit(i, Package.PageWidth, 640);
        int w = (int)(pw * 100), h = (int)(ph * 100);
        const string Unit = "e1=\"1\" e2=\"0\" e3=\"0\" e4=\"0\" e5=\"1\" e6=\"0\"";
        return $"<hp:run charPrIDRef=\"0\"><hp:pic id=\"{_id++}\" zOrder=\"0\" numberingType=\"PICTURE\" textWrap=\"TOP_AND_BOTTOM\" textFlow=\"BOTH_SIDES\" lock=\"0\" dropcapstyle=\"None\" href=\"\" groupLevel=\"0\" instid=\"{_id++}\" reverse=\"0\"><hp:offset x=\"0\" y=\"0\"/><hp:orgSz width=\"{w}\" height=\"{h}\"/><hp:curSz width=\"{w}\" height=\"{h}\"/><hp:flip horizontal=\"0\" vertical=\"0\"/><hp:rotationInfo angle=\"0\" centerX=\"{w / 2}\" centerY=\"{h / 2}\" rotateimage=\"1\"/><hp:renderingInfo><hc:transMatrix {Unit}/><hc:scaMatrix {Unit}/><hc:rotMatrix {Unit}/></hp:renderingInfo><hc:img binaryItemIDRef=\"image{_pictures.Count}\" bright=\"0\" contrast=\"0\" effect=\"REAL_PIC\" alpha=\"0\"/><hp:imgRect><hc:pt0 x=\"0\" y=\"0\"/><hc:pt1 x=\"{w}\" y=\"0\"/><hc:pt2 x=\"{w}\" y=\"{h}\"/><hc:pt3 x=\"0\" y=\"{h}\"/></hp:imgRect><hp:imgClip left=\"0\" right=\"{i.PixelWidth * 75}\" top=\"0\" bottom=\"{i.PixelHeight * 75}\"/><hp:inMargin left=\"0\" right=\"0\" top=\"0\" bottom=\"0\"/><hp:imgDim dimwidth=\"{i.PixelWidth * 75}\" dimheight=\"{i.PixelHeight * 75}\"/><hp:effects/><hp:sz width=\"{w}\" widthRelTo=\"ABSOLUTE\" height=\"{h}\" heightRelTo=\"ABSOLUTE\" protect=\"0\"/><hp:pos treatAsChar=\"1\" affectLSpacing=\"0\" flowWithText=\"1\" allowOverlap=\"0\" holdAnchorAndSO=\"0\" vertRelTo=\"PARA\" horzRelTo=\"COLUMN\" vertAlign=\"TOP\" horzAlign=\"LEFT\" vertOffset=\"0\" horzOffset=\"0\"/><hp:outMargin left=\"0\" right=\"0\" top=\"0\" bottom=\"0\"/><hp:shapeComment>{Package.E(i.Description)}</hp:shapeComment></hp:pic><hp:t/></hp:run>";
    }

    void Build(ExportDoc doc, string path)
    {
        if (doc.Title != "") _body.Append(P(Run(doc.Title, 20, Exporter.Deep, new Span { Bold = true }), after: 800));
        foreach (var part in doc.Parts)
            _body.Append(part switch
            {
                TextPart { Level: > 0 } p => P(Run("• ", 11, Exporter.Deep) + Runs(p.Spans), left: p.Level * 1500, indent: -950),
                TextPart p => P(Runs(p.Spans)),
                TablePart t => P(Run(t.Heading, 13, Exporter.Accent, new Span { Bold = true }), before: 1200, after: 400, keep: true) + P(Table(t)),
                PicturePart i => P(Picture(i), before: 600, after: 600, line: 100),
                _ => "",
            });

        using var z = new Package(path);
        z.Bytes("mimetype", Encoding.ASCII.GetBytes("application/hwp+zip"), compress: false); // 맨 앞에 압축하지 않고 두어야 한다.
        z.Xml("version.xml", "<hv:HCFVersion xmlns:hv=\"http://www.hancom.co.kr/hwpml/2011/version\" tagetApplication=\"WORDPROCESSOR\" major=\"5\" minor=\"1\" micro=\"1\" buildNumber=\"0\" os=\"1\" xmlVersion=\"1.5\" application=\"StickyMemo\" appVersion=\"1\"/>");
        z.Xml("META-INF/container.xml", "<ocf:container xmlns:ocf=\"urn:oasis:names:tc:opendocument:xmlns:container\" xmlns:hpf=\"http://www.hancom.co.kr/schema/2011/hpf\"><ocf:rootfiles><ocf:rootfile full-path=\"Contents/content.hpf\" media-type=\"application/hwpml-package+xml\"/></ocf:rootfiles></ocf:container>");
        z.Xml("META-INF/manifest.xml", "<odf:manifest xmlns:odf=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\"/>");
        z.Xml("settings.xml", $"<ha:HWPApplicationSetting {Ns}><ha:CaretPosition listIDRef=\"0\" paraIDRef=\"0\" pos=\"0\"/></ha:HWPApplicationSetting>");
        z.Xml("Contents/content.hpf", $"<opf:package {Ns} version=\"\" unique-identifier=\"\" id=\"\"><opf:metadata><opf:title>{Package.E(doc.Title)}</opf:title><opf:language>ko</opf:language></opf:metadata><opf:manifest><opf:item id=\"header\" href=\"Contents/header.xml\" media-type=\"application/xml\"/>{string.Concat(_pictures.Select((p, i) => $"<opf:item id=\"image{i + 1}\" href=\"BinData/image{i + 1}.{p.Ext}\" media-type=\"image/{(p.Ext == "jpg" ? "jpeg" : "png")}\" isEmbeded=\"1\"/>"))}<opf:item id=\"section0\" href=\"Contents/section0.xml\" media-type=\"application/xml\"/><opf:item id=\"settings\" href=\"settings.xml\" media-type=\"application/xml\"/></opf:manifest><opf:spine><opf:itemref idref=\"header\" linear=\"yes\"/><opf:itemref idref=\"section0\" linear=\"yes\"/></opf:spine></opf:package>");
        z.Xml("Contents/header.xml", Header());
        z.Xml("Contents/section0.xml", $"<hs:sec {Ns}>{WithPage(_body.ToString())}</hs:sec>");
        for (int i = 0; i < _pictures.Count; i++) z.Bytes($"BinData/image{i + 1}.{_pictures[i].Ext}", _pictures[i].Bytes);
    }

    /// <summary>용지 설정은 첫 문단의 맨 앞에 들어간다.</summary>
    string WithPage(string body)
    {
        if (body == "") body = P("");
        string Border(string type) => $"<hp:pageBorderFill type=\"{type}\" borderFillIDRef=\"1\" textBorder=\"PAPER\" headerInside=\"0\" footerInside=\"0\" fillArea=\"PAPER\"><hp:offset left=\"1417\" right=\"1417\" top=\"1417\" bottom=\"1417\"/></hp:pageBorderFill>";
        string Notes(string name, string place) => $"<hp:{name}><hp:autoNumFormat type=\"DIGIT\" userChar=\"\" prefixChar=\"\" suffixChar=\")\" supscript=\"0\"/><hp:noteLine length=\"-1\" type=\"SOLID\" width=\"0.12 mm\" color=\"#000000\"/><hp:noteSpacing betweenNotes=\"283\" belowLine=\"567\" aboveLine=\"850\"/><hp:numbering type=\"CONTINUOUS\" newNum=\"1\"/><hp:placement place=\"{place}\" beneathText=\"0\"/></hp:{name}>";
        var page = "<hp:run charPrIDRef=\"0\"><hp:secPr id=\"\" textDirection=\"HORIZONTAL\" spaceColumns=\"1134\" tabStop=\"8000\" tabStopVal=\"4000\" tabStopUnit=\"HWPUNIT\" outlineShapeIDRef=\"1\" memoShapeIDRef=\"0\" textVerticalWidthHead=\"0\" masterPageCnt=\"0\"><hp:grid lineGrid=\"0\" charGrid=\"0\" wonggojiFormat=\"0\"/><hp:startNum pageStartsOn=\"BOTH\" page=\"0\" pic=\"0\" tbl=\"0\" equation=\"0\"/><hp:visibility hideFirstHeader=\"0\" hideFirstFooter=\"0\" hideFirstMasterPage=\"0\" border=\"SHOW_ALL\" fill=\"SHOW_ALL\" hideFirstPageNum=\"0\" hideFirstEmptyLine=\"0\" showLineNumber=\"0\"/><hp:lineNumberShape restartType=\"0\" countBy=\"0\" distance=\"0\" startNumber=\"0\"/><hp:pagePr landscape=\"WIDELY\" width=\"59528\" height=\"84186\" gutterType=\"LEFT_ONLY\"><hp:margin header=\"2835\" footer=\"2835\" gutter=\"0\" left=\"5669\" right=\"5669\" top=\"2835\" bottom=\"2835\"/></hp:pagePr>"
            + Notes("footNotePr", "EACH_COLUMN") + Notes("endNotePr", "END_OF_DOCUMENT") + Border("BOTH") + Border("EVEN") + Border("ODD")
            + "</hp:secPr><hp:ctrl><hp:colPr id=\"\" type=\"NEWSPAPER\" layout=\"LEFT\" colCount=\"1\" sameSz=\"1\" sameGap=\"0\"/></hp:ctrl></hp:run>";
        int at = body.IndexOf('>') + 1;
        return body[..at] + page + body[at..];
    }

    string Header()
    {
        string[] langs = { "HANGUL", "LATIN", "HANJA", "JAPANESE", "OTHER", "SYMBOL", "USER" };
        string Each(string name, int value) => $"<hh:{name} {string.Join(" ", langs.Select(l => $"{l.ToLowerInvariant()}=\"{value}\""))}/>";
        string Fill(int id, bool line, string? color)
        {
            string Side(string n) => $"<hh:{n}Border type=\"{(line ? "SOLID" : "NONE")}\" width=\"0.12 mm\" color=\"#{Exporter.Line}\"/>";
            return $"<hh:borderFill id=\"{id}\" threeD=\"0\" shadow=\"0\" centerLine=\"NONE\" breakCellSeparateLine=\"0\"><hh:slash type=\"NONE\" Crooked=\"0\" isCounter=\"0\"/><hh:backSlash type=\"NONE\" Crooked=\"0\" isCounter=\"0\"/>{Side("left")}{Side("right")}{Side("top")}{Side("bottom")}<hh:diagonal type=\"SOLID\" width=\"0.1 mm\" color=\"#000000\"/>{(color == null ? "" : $"<hc:fillBrush><hc:winBrush faceColor=\"{color}\" hatchColor=\"#999999\" alpha=\"0\"/></hc:fillBrush>")}</hh:borderFill>";
        }
        var fonts = string.Concat(langs.Select(l => $"<hh:fontface lang=\"{l}\" fontCnt=\"1\"><hh:font id=\"0\" face=\"{Exporter.Font}\" type=\"TTF\" isEmbedded=\"0\"/></hh:fontface>"));
        var chars = string.Concat(_chars.Select((c, i) => $"<hh:charPr id=\"{i}\" height=\"{c.Pt * 100:0}\" textColor=\"#{c.Color}\" shadeColor=\"none\" useFontSpace=\"0\" useKerning=\"0\" symMark=\"NONE\" borderFillIDRef=\"2\">{Each("fontRef", 0)}{Each("ratio", 100)}{Each("spacing", 0)}{Each("relSz", 100)}{Each("offset", 0)}{(c.I ? "<hh:italic/>" : "")}{(c.B ? "<hh:bold/>" : "")}<hh:underline type=\"{(c.U ? "BOTTOM" : "NONE")}\" shape=\"SOLID\" color=\"#{c.Color}\"/><hh:strikeout shape=\"{(c.S ? "SOLID" : "NONE")}\" color=\"#{c.Color}\"/><hh:outline type=\"NONE\"/><hh:shadow type=\"NONE\" color=\"#C0C0C0\" offsetX=\"10\" offsetY=\"10\"/></hh:charPr>"));
        var paras = string.Concat(_paras.Select((p, i) => $"<hh:paraPr id=\"{i}\" tabPrIDRef=\"0\" condense=\"0\" fontLineHeight=\"0\" snapToGrid=\"0\" suppressLineNumbers=\"0\" checked=\"0\" textDir=\"LTR\"><hh:align horizontal=\"LEFT\" vertical=\"BASELINE\"/><hh:heading type=\"NONE\" idRef=\"0\" level=\"0\"/><hh:breakSetting breakLatinWord=\"KEEP_WORD\" breakNonLatinWord=\"KEEP_WORD\" widowOrphan=\"0\" keepWithNext=\"{(p.Keep ? 1 : 0)}\" keepLines=\"0\" pageBreakBefore=\"0\" lineWrap=\"BREAK\"/><hh:autoSpacing eAsianEng=\"0\" eAsianNum=\"0\"/><hh:margin><hc:intent value=\"{p.Indent}\" unit=\"HWPUNIT\"/><hc:left value=\"{p.Left}\" unit=\"HWPUNIT\"/><hc:right value=\"0\" unit=\"HWPUNIT\"/><hc:prev value=\"{p.Before}\" unit=\"HWPUNIT\"/><hc:next value=\"{p.After}\" unit=\"HWPUNIT\"/></hh:margin><hh:lineSpacing type=\"PERCENT\" value=\"{p.Line}\" unit=\"HWPUNIT\"/><hh:border borderFillIDRef=\"2\" offsetLeft=\"0\" offsetRight=\"0\" offsetTop=\"0\" offsetBottom=\"0\" connect=\"0\" ignoreMargin=\"0\"/></hh:paraPr>"));
        var heads = string.Concat(Enumerable.Range(1, 7).Select(l => $"<hh:paraHead start=\"1\" level=\"{l}\" align=\"LEFT\" useInstWidth=\"1\" autoIndent=\"1\" widthAdjust=\"0\" textOffsetType=\"PERCENT\" textOffset=\"50\" numFormat=\"DIGIT\" charPrIDRef=\"4294967295\" checkable=\"0\">^{l}.</hh:paraHead>"));
        return $"<hh:head {Ns} version=\"1.5\" secCnt=\"1\"><hh:beginNum page=\"1\" footnote=\"1\" endnote=\"1\" pic=\"1\" tbl=\"1\" equation=\"1\"/><hh:refList><hh:fontfaces itemCnt=\"7\">{fonts}</hh:fontfaces><hh:borderFills itemCnt=\"4\">{Fill(1, false, null)}{Fill(2, false, "none")}{Fill(3, true, null)}{Fill(4, true, "#" + Exporter.Tint)}</hh:borderFills><hh:charProperties itemCnt=\"{_chars.Count}\">{chars}</hh:charProperties><hh:tabProperties itemCnt=\"1\"><hh:tabPr id=\"0\" autoTabLeft=\"0\" autoTabRight=\"0\"/></hh:tabProperties><hh:numberings itemCnt=\"1\"><hh:numbering id=\"1\" start=\"0\">{heads}</hh:numbering></hh:numberings><hh:paraProperties itemCnt=\"{_paras.Count}\">{paras}</hh:paraProperties><hh:styles itemCnt=\"1\"><hh:style id=\"0\" type=\"PARA\" name=\"바탕글\" engName=\"Normal\" paraPrIDRef=\"0\" charPrIDRef=\"0\" nextStyleIDRef=\"0\" langID=\"1042\" lockForm=\"0\"/></hh:styles></hh:refList><hh:compatibleDocument targetProgram=\"HWP201X\"><hh:layoutCompatibility/></hh:compatibleDocument></hh:head>";
    }
}

/// <summary>메모 전체를 슬라이드 한 장에 담는다. 내용이 많으면 단을 나누고 글자를 줄인다.</summary>
static class Pptx
{
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", A = "http://schemas.openxmlformats.org/drawingml/2006/main", M = "http://schemas.openxmlformats.org/presentationml/2006/main";
    const double SlideW = 960, SlideH = 540, Side = 36, Gap = 24, LineHeight = 1.4;

    /// <summary>한 단에 차례로 쌓이는 조각. 표는 줄마다 나눠 담아 다음 단으로 이어질 수 있게 한다.</summary>
    record Unit(Part Part, Row? Row, double Height, double Before, double Head);
    internal record Placed(Part Part, Row? Row, double X, double Y, double W, double H, double Head);
    internal record Layout(double Size, int Columns, List<Placed> Items);

    internal static Layout Arrange(ExportDoc doc)
    {
        double top = doc.Title == "" ? 28 : 84, room = SlideH - top - 24;
        for (double size = 20; ; size -= size > 6 ? 0.5 : 0.25)
            for (int columns = 1; columns <= 4; columns++)
                if (Try(doc, size, columns, top, room, force: size <= 1) is { } layout) return layout;
    }

    static Layout? Try(ExportDoc doc, double size, int columns, double top, double room, bool force)
    {
        double width = (SlideW - Side * 2 - Gap * (columns - 1)) / columns;
        double Height(List<Span> spans, double w) => Exporter.Measure(spans, size, w * 0.96).Lines * size * LineHeight;
        var units = new List<Unit>();
        foreach (var part in doc.Parts)
            switch (part)
            {
                case TextPart p: units.Add(new(p, null, Height(p.Spans, width - Indent(p, size)), 0, 0)); break;
                case TablePart t:
                    units.Add(new(t, null, size * 1.15 * LineHeight + size * 0.3, size * 0.8, 0));
                    double head = Exporter.HeadWidth(t, size, width, size * 1.2);
                    foreach (var r in t.Rows)
                        units.Add(new(t, r, Math.Max(Height([new Span { Text = r.Head }], head - size), Height(r.Content, width - head - size)) + size * 0.6, 0, head));
                    break;
                case PicturePart i:
                    var (_, h) = Package.Fit(i, width, room * 0.6, 0.94 * Math.Min(1.3, size / 12));
                    units.Add(new(i, null, h, size * 0.6, 0));
                    break;
            }
        var items = new List<Placed>();
        int column = 0;
        double y = 0;
        for (int k = 0; k < units.Count; k++)
        {
            var u = units[k];
            double before = y == 0 ? 0 : k > 0 && units[k - 1].Part is TablePart && u.Part != units[k - 1].Part ? Math.Max(u.Before, size * 0.8) : u.Before;
            double need = u.Height + (u.Part is TablePart && u.Row == null ? units[k + 1].Height : 0); // 제목만 단 끝에 남기지 않는다.
            if (y + before + need > room && y > 0 && column + 1 < columns) { column++; y = 0; before = 0; }
            if (y + before + need > room && !force) return null;
            y += before;
            items.Add(new(u.Part, u.Row, Side + column * (width + Gap), top + y, width, u.Height, u.Head));
            y += u.Height;
        }
        return new Layout(size, columns, items);
    }

    static double Indent(TextPart p, double size) => p.Level * size;

    static long Emu(double pt) => (long)Math.Round(pt * 12700);
    static string Fill(string color) => $"<a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill>";
    static string Frame(double x, double y, double w, double h, string tag = "a") => $"<{tag}:xfrm><a:off x=\"{Emu(x)}\" y=\"{Emu(y)}\"/><a:ext cx=\"{Emu(w)}\" cy=\"{Emu(h)}\"/></{tag}:xfrm>";

    static string Run(string text, double size, string color, Span? s = null)
    {
        var props = $"lang=\"ko-KR\" altLang=\"en-US\" sz=\"{Math.Max(100, Math.Round(size * 100)):0}\"{(s?.Bold == true ? " b=\"1\"" : "")}{(s?.Italic == true ? " i=\"1\"" : "")}{(s?.Underline == true ? " u=\"sng\"" : "")}{(s?.Strike == true ? " strike=\"sngStrike\"" : "")}";
        return string.Join($"<a:br><a:rPr {props}/></a:br>", text.Split('\n').Select(t => t == "" ? "" : $"<a:r><a:rPr {props}>{Fill(color)}</a:rPr><a:t>{Package.E(t)}</a:t></a:r>"));
    }

    static string Runs(List<Span> spans, double size) => string.Concat(spans.Where(s => s.Text != "").Select(s => Run(s.Text, size, Exporter.Deep, s)));

    static string P(string runs, double size, string attributes = "", string bullet = "<a:buNone/>") =>
        $"<a:p><a:pPr {attributes}><a:lnSpc><a:spcPts val=\"{Math.Round(size * LineHeight * 100):0}\"/></a:lnSpc><a:spcBef><a:spcPts val=\"0\"/></a:spcBef>{bullet}</a:pPr>{runs}<a:endParaRPr lang=\"ko-KR\" sz=\"{Math.Max(100, Math.Round(size * 100)):0}\"/></a:p>";

    static string Box(int id, string name, double x, double y, double w, double h, string paragraphs, string fill = "<a:noFill/>", string body = "lIns=\"0\" tIns=\"0\" rIns=\"0\" bIns=\"0\"") =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name} {id}\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr><p:spPr>{Frame(x, y, w, h)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>{fill}</p:spPr><p:txBody><a:bodyPr wrap=\"square\" {body}><a:noAutofit/></a:bodyPr><a:lstStyle/>{paragraphs}</p:txBody></p:sp>";

    public static void Write(ExportDoc doc, string path)
    {
        var layout = Arrange(doc);
        double size = layout.Size;
        var shapes = new StringBuilder();
        var pictures = new List<PicturePart>();
        int id = 2;
        if (doc.Title != "")
        {
            double t = 26;
            while (t > 10 && Exporter.Measure([new Span { Text = doc.Title, Bold = true }], t).Width > SlideW - Side * 2 - 10) t--;
            shapes.Append(Box(id++, "제목", 0, 0, SlideW, 62, P(Run(doc.Title, t, "FFFFFF", new Span { Bold = true }), t), Fill(Exporter.Deep), $"lIns=\"{Emu(Side)}\" tIns=\"0\" rIns=\"{Emu(Side)}\" bIns=\"0\" anchor=\"ctr\""));
        }
        var items = layout.Items;
        for (int k = 0; k < items.Count;)
        {
            var first = items[k];
            // 같은 단에서 이어지는 문단은 글 상자 하나로, 이어지는 줄은 표 하나로 묶는다.
            int end = k + 1;
            if (first.Part is TextPart) while (end < items.Count && items[end].Part is TextPart && items[end].X == first.X) end++;
            else if (first.Row != null) while (end < items.Count && items[end].Row != null && items[end].Part == first.Part && items[end].X == first.X) end++;
            var group = items.GetRange(k, end - k);
            double height = group.Sum(g => g.H);
            if (first.Part is TextPart)
                shapes.Append(Box(id++, "글", first.X, first.Y, first.W, height, string.Concat(group.Select(g =>
                {
                    var p = (TextPart)g.Part;
                    return p.Level == 0 ? P(Runs(p.Spans, size), size) : P(Runs(p.Spans, size), size, $"marL=\"{Emu(Indent(p, size))}\" indent=\"{-Emu(size * 0.8)}\"", "<a:buFont typeface=\"Arial\"/><a:buChar char=\"•\"/>");
                }))));
            else if (first.Row != null)
            {
                string Cell(string p, string fill) => $"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/>{p}</a:txBody><a:tcPr marL=\"{Emu(size * 0.45)}\" marR=\"{Emu(size * 0.45)}\" marT=\"{Emu(size * 0.25)}\" marB=\"{Emu(size * 0.25)}\">{string.Concat(new[] { "lnL", "lnR", "lnT", "lnB" }.Select(l => $"<a:{l} w=\"9525\">{Fill(Exporter.Line)}</a:{l}>"))}{fill}</a:tcPr></a:tc>";
                shapes.Append($"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"{id}\" name=\"표 {id++}\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr>{Frame(first.X, first.Y, first.W, height, "p")}<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr/><a:tblGrid><a:gridCol w=\"{Emu(first.Head)}\"/><a:gridCol w=\"{Emu(first.W - first.Head)}\"/></a:tblGrid>"
                    + string.Concat(group.Select(g => $"<a:tr h=\"{Emu(g.H)}\">{Cell(P(Run(g.Row!.Head, size, Exporter.Accent), size), Fill(Exporter.Tint))}{Cell(P(Runs(g.Row.Content, size), size), Fill("FFFFFF"))}</a:tr>"))
                    + "</a:tbl></a:graphicData></a:graphic></p:graphicFrame>");
            }
            else if (first.Part is TablePart t)
                shapes.Append(Box(id++, "제목", first.X, first.Y, first.W, first.H, P(Run(t.Heading, size * 1.15, Exporter.Accent, new Span { Bold = true }), size * 1.15)));
            else if (first.Part is PicturePart i)
            {
                pictures.Add(i);
                shapes.Append($"<p:pic><p:nvPicPr><p:cNvPr id=\"{id}\" name=\"이미지 {id++}\" descr=\"{Package.E(i.Description)}\"/><p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed=\"img{pictures.Count}\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr>{Frame(first.X, first.Y, i.Width * first.H / i.Height, first.H)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>");
            }
            k = end;
        }

        using var z = new Package(path);
        string Rels(params string[] items) => $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{string.Concat(items)}</Relationships>";
        string Rel(string rid, string type, string target) => $"<Relationship Id=\"{rid}\" Type=\"{R}/{type}\" Target=\"{target}\"/>";
        string Tree(string content) => $"<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>{content}</p:spTree></p:cSld>";
        const string Ns = $"xmlns:a=\"{A}\" xmlns:r=\"{R}\" xmlns:p=\"{M}\"", Type = "application/vnd.openxmlformats-officedocument.presentationml.";
        z.Xml("[Content_Types].xml", $"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"jpg\" ContentType=\"image/jpeg\"/><Override PartName=\"/ppt/presentation.xml\" ContentType=\"{Type}presentation.main+xml\"/><Override PartName=\"/ppt/slides/slide1.xml\" ContentType=\"{Type}slide+xml\"/><Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"{Type}slideLayout+xml\"/><Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"{Type}slideMaster+xml\"/><Override PartName=\"/ppt/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/></Types>");
        z.Xml("_rels/.rels", Rels(Rel("rId1", "officeDocument", "ppt/presentation.xml")));
        z.Xml("ppt/presentation.xml", $"<p:presentation {Ns}><p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst><p:sldIdLst><p:sldId id=\"256\" r:id=\"rId2\"/></p:sldIdLst><p:sldSz cx=\"{Emu(SlideW)}\" cy=\"{Emu(SlideH)}\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
        z.Xml("ppt/_rels/presentation.xml.rels", Rels(Rel("rId1", "slideMaster", "slideMasters/slideMaster1.xml"), Rel("rId2", "slide", "slides/slide1.xml"), Rel("rId3", "theme", "theme/theme1.xml")));
        z.Xml("ppt/slides/slide1.xml", $"<p:sld {Ns}>{Tree(shapes.ToString())}<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
        z.Xml("ppt/slides/_rels/slide1.xml.rels", Rels(pictures.Select((p, i) => Rel($"img{i + 1}", "image", $"../media/image{i + 1}.{p.Ext}")).Prepend(Rel("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml")).ToArray()));
        z.Xml("ppt/slideLayouts/slideLayout1.xml", $"<p:sldLayout {Ns} type=\"blank\" preserve=\"1\">{Tree("").Replace("<p:cSld>", "<p:cSld name=\"빈 화면\">")}<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
        z.Xml("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Rels(Rel("rId1", "slideMaster", "../slideMasters/slideMaster1.xml")));
        z.Xml("ppt/slideMasters/slideMaster1.xml", $"<p:sldMaster {Ns}>{Tree("").Replace("<p:cSld>", "<p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>")}<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/><p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst><p:txStyles><p:titleStyle/><p:bodyStyle/><p:otherStyle/></p:txStyles></p:sldMaster>");
        z.Xml("ppt/slideMasters/_rels/slideMaster1.xml.rels", Rels(Rel("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), Rel("rId2", "theme", "../theme/theme1.xml")));
        string Color(string name, string hex) => $"<a:{name}><a:srgbClr val=\"{hex}\"/></a:{name}>";
        string Thrice(string s) => s + s + s;
        string fonts = $"<a:latin typeface=\"{Exporter.Font}\"/><a:ea typeface=\"{Exporter.Font}\"/><a:cs typeface=\"\"/>";
        const string Ph = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
        z.Xml("ppt/theme/theme1.xml", $"<a:theme xmlns:a=\"{A}\" name=\"StickyMemo\"><a:themeElements><a:clrScheme name=\"StickyMemo\">{Color("dk1", "000000")}{Color("lt1", "FFFFFF")}{Color("dk2", Exporter.Deep)}{Color("lt2", Exporter.Tint)}{Color("accent1", "378ADD")}{Color("accent2", "7F77DD")}{Color("accent3", "1D9E75")}{Color("accent4", "D85A30")}{Color("accent5", "D4537E")}{Color("accent6", "5E5E5E")}{Color("hlink", Exporter.Accent)}{Color("folHlink", "534AB7")}</a:clrScheme><a:fontScheme name=\"StickyMemo\"><a:majorFont>{fonts}</a:majorFont><a:minorFont>{fonts}</a:minorFont></a:fontScheme><a:fmtScheme name=\"StickyMemo\"><a:fillStyleLst>{Thrice(Ph)}</a:fillStyleLst><a:lnStyleLst>{Thrice($"<a:ln w=\"9525\">{Ph}</a:ln>")}</a:lnStyleLst><a:effectStyleLst>{Thrice("<a:effectStyle><a:effectLst/></a:effectStyle>")}</a:effectStyleLst><a:bgFillStyleLst>{Thrice(Ph)}</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>");
        for (int i = 0; i < pictures.Count; i++) z.Bytes($"ppt/media/image{i + 1}.{pictures[i].Ext}", pictures[i].Bytes);
    }
}
