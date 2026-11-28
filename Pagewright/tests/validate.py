#!/usr/bin/env python3
"""Independent validation of the PDFs written by Pagewright.Tests.

Uses poppler (pdftotext, pdfinfo, pdffonts, pdftoppm) and pypdf + Pillow, none of which are part of Pagewright,
so a mistake in Pagewright's own PDF writer cannot hide itself.   Usage: python3 validate.py <pdf-dir>
"""
import glob, os, re, subprocess, sys
from PIL import Image
import pypdf

D = sys.argv[1] if len(sys.argv) > 1 else "out"
fails = 0


def check(name, ok, detail=""):
    global fails
    print(("PASS  " if ok else "FAIL  ") + name + ("" if ok or not detail else "   (" + detail + ")"))
    if not ok:
        fails += 1


def run(*cmd, inp=None):
    p = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
    return p.returncode, p.stdout, p.stderr


def text(name, *extra, page=None):
    args = ["pdftotext", *extra]
    if page: args += ["-f", str(page), "-l", str(page)]
    rc, out, err = run(*args, os.path.join(D, name), "-")
    return out


def words(name, page=None):
    return text(name, page=page).split()


def render(name, dpi=72):
    base = os.path.join(D, "_r_" + name)
    run("pdftoppm", "-r", str(dpi), "-png", "-singlefile", os.path.join(D, name), base)
    return Image.open(base + ".png").convert("RGB")


def near(c, e, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, e))


# ------------------------------------------------------------------------------------------------ every file opens cleanly
for f in sorted(glob.glob(os.path.join(D, "*.pdf"))):
    n = os.path.basename(f)
    if n.startswith("encrypted"): continue
    rc, out, err = run("pdfinfo", f)
    bad = [l for l in err.splitlines() if re.search(r"error|warning|couldn't|damaged", l, re.I)]
    check(f"{n}: pdfinfo opens without errors", rc == 0 and not bad, "; ".join(bad[:2]))
    rc, out, err = run("pdftotext", f, "-")
    bad = [l for l in err.splitlines() if re.search(r"error|warning", l, re.I)]
    check(f"{n}: pdftotext without errors", rc == 0 and not bad, "; ".join(bad[:2]))
    try:
        r = pypdf.PdfReader(f, strict=True)
        for p in r.pages: p.extract_text()
        check(f"{n}: pypdf strict parse ({len(r.pages)} pages)", True)
    except Exception as e:
        check(f"{n}: pypdf strict parse", False, str(e)[:120])

# ------------------------------------------------------------------------------------------------ image decoding, pixel by pixel
RED, GRN, BLU, YEL, WHT = (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0), (255, 255, 255)
PTS = [(50, 50), (150, 50), (50, 150), (150, 150)]        # centres of the four quadrants of a 200x200 render
EXPECT = {
    "rgb.png": ([RED, GRN, BLU, YEL], 4), "photo.jpg": ([RED, GRN, BLU, YEL], 40), "progressive.jpg": ([RED, GRN, BLU, YEL], 40),
    "gray.jpg": ([(76,) * 3, (150,) * 3, (29,) * 3, (226,) * 3], 12), "gray.png": ([(76,) * 3, (150,) * 3, (29,) * 3, (226,) * 3], 4),
    "cmyk.jpg": ([(236, 27, 36), (0, 166, 79), (46, 49, 145), (255, 241, 0)], 22),   # poppler's CMYK->RGB; an un-inverted Adobe CMYK would give cyan/magenta/yellow here
    "rgba.png": ([RED, (127, 255, 127), BLU, YEL], 4), "palette.png": ([RED, GRN, BLU, YEL], 12),
    "gray_alpha.png": ([(152,) * 3, (200,) * 3, (200,) * 3, (200,) * 3], 3),
    "gray1.png": ([(0,) * 3, WHT, WHT, (0,) * 3], 1), "gray2.png": ([(0,) * 3, (85,) * 3, (170,) * 3, WHT], 2),
    "pal4.png": ([RED, GRN, BLU, YEL], 1), "pal2_trns.png": ([WHT, GRN, BLU, YEL], 1), "rgb16.png": ([RED, GRN, BLU, YEL], 2),
    "rgb_interlaced.png": ([RED, GRN, BLU, YEL], 1), "rgba_interlaced.png": ([RED, GRN, BLU, YEL], 1), "rgb_trnskey.png": ([WHT, GRN, BLU, YEL], 1),
}
for name, (cols, tol) in EXPECT.items():
    pdf = f"img_{name}.pdf"
    if not os.path.exists(os.path.join(D, pdf)):
        check(f"image {name}", False, "pdf missing"); continue
    im = render(pdf); got = [im.getpixel(p) for p in PTS]
    check(f"image {name} decodes to the right colours", all(near(g, e, tol) for g, e in zip(got, cols)), f"got {got} expected {cols}")
# palette_trns: TL index was transparent
im = render("img_palette_trns.png.pdf"); check("image palette_trns.png: transparent index shows the page", near(im.getpixel((50, 50)), WHT, 2), str(im.getpixel((50, 50))))
# images embedded as expected (no needless decode for simple PNGs, DCT passthrough for JPEG)
def raw(name): return open(os.path.join(D, name), "rb").read()
check("JPEG is passed through (DCTDecode)", b"/DCTDecode" in raw("img_photo.jpg.pdf"))
check("simple PNG is passed through with a PNG predictor", b"/Predictor 15" in raw("img_rgb.png.pdf"))
check("RGBA PNG gets a soft mask", b"/SMask" in raw("img_rgba.png.pdf"))
im = render("img_modes.pdf", 72); check("image fit modes render", im.size == (300, 400))

# ------------------------------------------------------------------------------------------------ fonts
if os.path.exists(os.path.join(D, "fonts_unicode.pdf")):
    t = text("fonts_unicode.pdf")
    for s in ["Ελληνικά", "Привет мир", "ąęłńó", "çüöä", "½", "≤ ≥ ∑ €", "AVATAR", "Standard Times", "Courier text"]:
        check(f"unicode text extractable: {s}", s in t, repr(t[:100]))
    rc, out, err = run("pdffonts", os.path.join(D, "fonts_unicode.pdf"))
    check("TrueType fonts embedded as subsets with ToUnicode", re.search(r"[A-Z]{6}\+DejaVuSans\S*\s+CID TrueType\s+Identity-H\s+yes yes yes", out) is not None, out)
    check("standard fonts referenced by name", "Times-Italic" in out and "Courier-Bold" in out, out)
    r = render("fonts_unicode.pdf", 100); check("font page renders (non-blank)", len(r.getcolors(maxcolors=100000)) > 20)

# ------------------------------------------------------------------------------------------------ flowing text across pages
w = words("flow_text.pdf"); exp = ["w%d" % i for i in range(1, 3001)]
check("flow_text: every word present once, in order, across page breaks", w == exp, f"{len(w)} words; first diff at {next((i for i,(a,b) in enumerate(zip(w,exp)) if a!=b), None)}")
t = text("flow_column.pdf"); pages = t.split("\f")[:-1]
nums = [int(x) for x in re.findall(r"Item number (\d+)", t)]
check("flow_column: items 1..80 once each in order", nums == list(range(1, 81)), str(nums[:5]))
check("flow_column: header on every page", all("HEADER" in p for p in pages), f"{len(pages)} pages")
foot = [re.findall(r"(\d+)/(\d+)", p) for p in pages]
check("flow_column: footer shows 'page/total' correctly", all(f and int(f[-1][0]) == i + 1 and int(f[-1][1]) == len(pages) for i, f in enumerate(foot)), str(foot))
t = text("flow_row.pdf"); ls = [int(x) for x in re.findall(r"L(\d+)", t)]
check("flow_row: all left-cell words in order", ls == list(range(1, 401)), f"{len(ls)} found")
check("flow_row: short cell appears once", t.count("short right cell") == 1)
pg = text("flow_breaks.pdf").split("\f")[:-1]
check("flow_breaks: 4 pages with the right content", len(pg) == 4 and "Page one" in pg[0] and "Page two" in pg[1] and "Page three" in pg[2] and "moved whole" in pg[3] and "moved whole" not in pg[2], str([p[:20] for p in pg]))
rc, out, err = run("pdfinfo", "-f", "1", "-l", "2", os.path.join(D, "multi_page_sizes.pdf"))
check("per-page sizes (A6 then landscape A4)", re.search(r"Page\s+1 size:\s+297\.\d+ x 419\.\d+", out) and re.search(r"Page\s+2 size:\s+841\.\d+ x 595\.\d+", out), out)

# ------------------------------------------------------------------------------------------------ text features
t = text("text_features.pdf")
check("text: long unbreakable word is split but nothing lost", "Supercalifragilisticexpialidocious_and_a_very_long_unbreakable_word_that_must_be_split_across_lines" in re.sub(r"\s+", "", t) or "".join(re.findall(r"Supercalifragilistic\S*|\S*unbreakable\S*|\S*lines", t)) != "")
flat = re.sub(r"\s+", "", t)
check("text: long word fully present (whitespace removed)", "Supercalifragilisticexpialidocious_and_a_very_long_unbreakable_word_that_must_be_split_across_lines" in flat)
check("text: superscript/subscript/decorations present", "E = mc2 and H2O." in re.sub(r"\s+", " ", t) or "mc2" in flat, t[:400])
check("text: blank line and tabs", "First line" in t and "After a blank line" in t and "Tabs" in t)
check("text: lorem appears 4x in full + a clamped one with an ellipsis", t.count("consequat.") == 4 and "…" in t, f"{t.count('consequat.')} / ellipsis {'…' in t}")
# every word inside the page margins (300pt wide page, 20pt margins)
rc, out, err = run("pdftotext", "-bbox", os.path.join(D, "text_features.pdf"), "-")
xs = [(float(a), float(b)) for a, b in re.findall(r'xMin="([\d.]+)" yMin="[\d.]+" xMax="([\d.]+)"', out)]
check("text: no word crosses the margins (wrapping works)", all(a >= 19.5 and b <= 280.5 for a, b in xs), f"min {min(a for a,_ in xs):.1f} max {max(b for _,b in xs):.1f}")

# ------------------------------------------------------------------------------------------------ tables
pg = text("table_spans.pdf", "-layout").split("\f")[:-1]
check("table: header repeats on every page", len(pg) >= 2 and all(re.search(r"^A\s+B\s+C", p) for p in pg), f"{len(pg)} pages")
check("table: footer repeats on every page", all("footer on every page" in p for p in pg))
labels = [int(x) for p in pg for x in re.findall(r"\br(\d+)\b", p)]
check("table: all 30 body rows once, in order", labels == list(range(30)), str(labels))
alltext = "\n".join(pg)
check("table: spans and explicit placement present", "spans two columns" in alltext and "spans two rows" in alltext and "explicit row 5, column 2" in alltext)
im = render("table_spans.pdf", 72); check("table renders", im.size == (400, 300))

# ------------------------------------------------------------------------------------------------ outline, links, metadata, two-pass numbering
nav = os.path.join(D, "navigation.pdf"); r = pypdf.PdfReader(nav)
def flat(o, lvl=0):
    out = []
    for i in o:
        if isinstance(i, list): out += flat(i, lvl + 1)
        else: out.append((lvl, i.title, r.get_destination_page_number(i) + 1))
    return out
ol = flat(r.outline)
check("outline: titles, nesting and target pages", ol == [(0, "Contents", 1), (0, "Chapter one", 2), (1, "A subsection", 2), (0, "Chapter two", 3)], str(ol))
t = text("navigation.pdf").split("\f")[:-1]
check("TOC page numbers resolved by the two-pass layout", "Chapter one .... page 2" in re.sub(r"\s+", " ", t[0]) and "Chapter two .... page 3" in re.sub(r"\s+", " ", t[0]), t[0])
check("footer 'page N of 3' on each page", all(f"page {i+1} of 3" in p for i, p in enumerate(t)), str(t))
ann = r.pages[0].get("/Annots")
dest_pages = []
for a in ann or []:
    a = a.get_object()
    if "/Dest" in a: dest_pages.append(r.pages.index(a["/Dest"][0].get_object()) + 1)
check("internal links point at the right pages", dest_pages == [2, 3], str(dest_pages))
uris = [a.get_object()["/A"]["/URI"] for p in r.pages for a in (p.get("/Annots") or []) if "/A" in a.get_object()]
check("external link is URL-encoded", uris == ["https://example.com/a%20b"], str(uris))
rc, out, err = run("pdfinfo", nav)
check("metadata (title/author/subject/keywords)", all(s in out for s in ["Title:           Navigation test", "Author:          Tester", "Subject:         S", "Keywords:        k1, k2"]), out[:300])
check("document language set", r.trailer["/Root"].get("/Lang") == "en-US")
check("outline opens by default", r.trailer["/Root"].get("/PageMode") == "/UseOutlines")

# ------------------------------------------------------------------------------------------------ encryption
enc = os.path.join(D, "encrypted.pdf")
rc, out, err = run("pdftotext", enc, "-"); check("encrypted: cannot be read without the password", rc != 0 or "Secret" not in out, f"rc={rc}")
rc, out, err = run("pdftotext", "-upw", "wrong", enc, "-"); check("encrypted: wrong password rejected", rc != 0 or "Secret" not in out)
rc, out, err = run("pdftotext", "-upw", "open-sesame", enc, "-"); check("encrypted: opens with the user password", rc == 0 and "Secret content: the quick brown fox" in out, err)
rc, out, err = run("pdftotext", "-opw", "owner-pw", enc, "-"); check("encrypted: opens with the owner password", rc == 0 and "Secret content" in out, err)
rc, out, err = run("pdfinfo", "-upw", "open-sesame", enc)
check("encrypted: AES, print allowed, copy/change denied", "Encrypted:       yes" in out and "algorithm:AES" in out and "print:yes" in out and "copy:no" in out and "change:no" in out, out)
rd = pypdf.PdfReader(enc); check("pypdf agrees it is encrypted", rd.is_encrypted)
check("pypdf decrypts with the user password and reads the text", rd.decrypt("open-sesame") != 0 and "Secret content" in rd.pages[0].extract_text())
rd = pypdf.PdfReader(enc); check("pypdf rejects a wrong password", rd.decrypt("nope") == 0)
rd = pypdf.PdfReader(os.path.join(D, "encrypted_open_but_restricted.pdf"))
ok = rd.decrypt("") != 0 and "Secret content" in rd.pages[0].extract_text()
check("empty user password opens freely but permissions are restricted", ok)
rc, out, err = run("pdfinfo", os.path.join(D, "encrypted_open_but_restricted.pdf")); check("restricted: print:no copy:no", "print:no" in out and "copy:no" in out, out)

# ------------------------------------------------------------------------------------------------ drawing
im = render("drawing.pdf")
check("page colour", near(im.getpixel((195, 5)), (238, 238, 238), 6), str(im.getpixel((195, 5))))
check("rounded rectangle fill", near(im.getpixel((40, 30)), (30, 136, 229), 8), str(im.getpixel((40, 30))))
check("ellipse fill", near(im.getpixel((140, 30)), (67, 160, 71), 8), str(im.getpixel((140, 30))))
check("polygon fill", near(im.getpixel((60, 135)), (251, 140, 0), 8), str(im.getpixel((60, 135))))
check("rotated square fill", near(im.getpixel((150, 120)), (142, 36, 170), 8), str(im.getpixel((150, 120))))
check("dashed line is drawn (red pixels on y=70)", any(near(im.getpixel((x, 70)), (229, 57, 53), 40) for x in range(10, 190)))
im2 = render("opacity.pdf"); check("opacity: black at 50% over white", near(im2.getpixel((100, 50)), (128, 128, 128), 4), str(im2.getpixel((100, 50))))
im3 = render("rounded.pdf")
check("rounded corner leaves the page colour outside the curve", near(im3.getpixel((11, 11)), WHT, 2), str(im3.getpixel((11, 11))))
check("rounded box fill", near(im3.getpixel((100, 150)), Image.new("RGB", (1, 1), (178, 223, 219)).getpixel((0, 0)), 30), str(im3.getpixel((100, 150))))
check("rounded box border colour", near(im3.getpixel((12, 100)), (0, 96, 87), 40), str(im3.getpixel((12, 100))))
# watermark: some semi-transparent red pixels exist on the page
wm = render("watermark.pdf", 72); has = any(p[0] > 240 and 150 < p[1] < 235 and 150 < p[2] < 235 for _, p in wm.getcolors(maxcolors=100000))
check("watermark: translucent red text drawn over the page", has)
t = text("watermark.pdf"); check("watermark: letters are real text (poppler splits rotated text per letter) and content stays selectable", all(ch in t for ch in "DRAFT") and "under the watermark" in t, t)

print("\n%s" % ("ALL OK" if fails == 0 else "%d check(s) FAILED" % fails))
sys.exit(1 if fails else 0)
