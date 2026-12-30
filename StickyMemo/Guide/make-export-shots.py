"""내보내기 예시 화면을 만든다. 먼저 테스트 프로그램의 guide-export로 예시 파일을 만든다.
사용법: python Guide/make-export-shots.py <예시 폴더>
예시 폴더에 다른 프로그램으로 연 화면이 있어야 한다: docx.pdf(Word), pptx.png(PowerPoint), hwp-win.png(한글 창)"""
import html, io, os, subprocess, sys
import pymupdf
from PIL import Image, ImageChops, ImageDraw
src = os.path.abspath(sys.argv[1]); out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'images'); name = '제주 여행 준비'
edge = r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'

def trim(im, pad=36):
    im = im.convert('RGB'); x0, y0, x1, y1 = ImageChops.difference(im, Image.new('RGB', im.size, 'white')).getbbox()
    c = Image.new('RGB', (x1 - x0 + pad * 2, y1 - y0 + pad * 2), 'white'); c.paste(im.crop((x0, y0, x1, y1)), (pad, pad)); return c

def save(im, key, width=900):
    im = im.resize((width, round(im.height * width / im.width)), Image.LANCZOS); ImageDraw.Draw(im).rectangle((0, 0, im.width - 1, im.height - 1), outline='#C5D2DE', width=2)
    im.save(os.path.join(out, f'export-{key}.png'), optimize=True); print(key, im.size)

def page(path):
    p = pymupdf.open(path); assert len(p) == 1, path; m = p[0].get_pixmap(dpi=150); return Image.frombytes('RGB', (m.width, m.height), m.samples)

def shot(url, w, h):
    png = os.path.join(src, 'shot.png')
    subprocess.run([edge, '--headless=new', '--disable-gpu', '--no-first-run', '--hide-scrollbars', '--force-device-scale-factor=2', '--user-data-dir=' + os.path.join(src, 'edge'), f'--window-size={w},{h}', '--screenshot=' + png, url], timeout=40, check=True, stderr=subprocess.DEVNULL)
    return Image.open(png).convert('RGB')

def uri(path): return 'file:///' + path.replace('\\', '/')
Image.open(os.path.join(src, 'export-note.png')).save(os.path.join(out, 'export-note.png'), optimize=True)
save(trim(page(os.path.join(src, 'files', name + '.pdf'))), 'pdf')
save(trim(page(os.path.join(src, 'docx.pdf'))), 'docx')
hwp = Image.open(os.path.join(src, 'hwp-win.png')).convert('RGB'); d = ImageDraw.Draw(hwp)
for x in (328, 1158): d.rectangle((x, 296, x + 27, 326), fill='white')  # 쪽 여백 표시
save(trim(hwp.crop((300, 296, 1210, 1040))), 'hwpx')
save(Image.open(os.path.join(src, 'pptx.png')).convert('RGB'), 'pptx', 1300)
save(trim(shot(uri(os.path.join(src, 'files', name + '.html')), 760, 1100)), 'html')
for ext in ('md', 'txt'):
    text = io.open(os.path.join(src, 'files', f'{name}.{ext}'), encoding='utf-8-sig').read().strip()
    tmp = os.path.join(src, 'text.html')
    io.open(tmp, 'w', encoding='utf-8').write(f'<meta charset=utf-8><body style="margin:20px;font:15px/1.6 Consolas,\'Malgun Gothic\';white-space:pre-wrap;color:#22303f">{html.escape(text)}')
    save(trim(shot(uri(tmp), 500, 1000)), ext, 760)
