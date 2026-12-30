import io
pts=[l.split(' ',2) for l in io.open('Guide/images/overview.txt',encoding='utf-8-sig').read().split('\n') if l.strip()]
W,H=map(float,pts[-1][:2]); pts=pts[:-1]
desc={"메모 색 바꾸기":("메모 색","누르면 색과 메뉴가 열립니다."),"새 메모 (Ctrl+N)":("새 메모","메모를 하나 더 만듭니다."),"항상 위에 표시":("항상 위에 표시","다른 창에 가려지지 않게 고정합니다."),"메뉴":("메뉴","색, 메모 목록, 메모 삭제가 있습니다."),"메모 닫기 (Ctrl+W)":("닫기","창만 닫힙니다. 목록에서 다시 열 수 있습니다."),"굵게 (Ctrl+B)":("굵게",""),"기울임꼴 (Ctrl+I)":("기울임꼴",""),"밑줄 (Ctrl+U)":("밑줄",""),"취소선 (Ctrl+T)":("취소선",""),"글머리 기호 (Ctrl+Shift+L)":("글머리 기호","본문에서만 쓸 수 있습니다."),"이미지 추가":("이미지 추가",""),"그리기":("그리기",""),"화면 캡처 (Ctrl+Shift+S)":("화면 캡처",""),"작업 항목 넣기":("작업 항목 넣기",""),"일정표 넣기":("일정표 넣기","")}
dots=''.join(f'<b class="dot" style="left:{float(x)/W*100:.2f}%;top:{(float(y)+(-23 if float(y)<100 else 25))/H*100:.2f}%">{i}</b>' for i,(x,y,t) in enumerate(pts,1))
rows=''.join(f'<tr><td><b class="num">{i}</b></td><td><strong>{desc[t][0]}</strong>{("<br><span>"+desc[t][1]+"</span>") if desc[t][1] else ""}</td></tr>' for i,(x,y,t) in enumerate(pts,1))
r1=''.join(rows.split('</tr>')[k]+'</tr>' for k in range(5)); r2=''.join(rows.split('</tr>')[k]+'</tr>' for k in range(5,15))
pages=[]
def P(title,body): pages.append((title,body))
img=lambda n,w,alt:f'<img src="images/{n}.png" style="width:{w}mm" alt="{alt}">'
P(None,f'''<div class="cover"><p class="tag">사용 가이드 · 버전 1.0</p><h1>StickyMemo</h1><p class="lead">바탕 화면에 띄워 두는 메모에 작업 항목과 일정표, 이미지와 그림까지 함께 담을 수 있습니다.</p>
<div class="hero">{img("overview",74,"메모 예시")}{img("list",74,"메모 목록 예시")}</div>
<div class="three"><div><h3>적은 그대로 저장</h3><p>저장 버튼이 없습니다. 쓰는 동안 자동으로 저장됩니다.</p></div><div><h3>이 PC에만 보관</h3><p>메모를 인터넷으로 보내지 않습니다. 계정도 필요 없습니다.</p></div><div><h3>설치 없이 실행</h3><p>압축을 풀고 프로그램을 실행하면 바로 쓸 수 있습니다.</p></div></div></div>''')
P('시작하기','''<ol class="steps"><li><strong>압축을 먼저 풉니다.</strong> 받은 zip 파일을 오른쪽 클릭하고 <em>압축 풀기</em>를 누릅니다. 압축 파일 안에서 바로 실행하지 마세요.</li><li><strong>폴더를 계속 둘 곳으로 옮깁니다.</strong> 예를 들어 <code>문서</code> 폴더가 좋습니다. 다운로드 폴더는 정리하다가 지우기 쉽습니다.</li><li><strong><code>StickyMemo.exe</code>를 두 번 클릭합니다.</strong> 처음에는 준비하느라 몇 초 걸릴 수 있습니다. 빈 메모가 나타나면 바로 쓰면 됩니다.</li></ol>
<div class="note"><h3>“Windows의 PC 보호” 창이 나오면</h3><p>개인이 만든 프로그램이라 게시자 서명이 없어서 나오는 안내입니다. 아는 사람에게 직접 받은 파일이 맞다면 <em>추가 정보</em>를 누른 다음 <em>실행</em>을 누르세요. 회사 PC에서는 보안 정책 때문에 실행이 막힐 수 있습니다.</p></div>
<h2>Windows를 켤 때 자동으로 실행됩니다</h2><p>프로그램을 처음 실행하면 자동 실행이 켜집니다. PC를 다시 켜도 열려 있던 메모가 같은 자리에 나타납니다. 원하지 않으면 메모 목록의 <em>설정</em>에서 <em>Windows 시작 시 자동 실행</em>을 끄세요. 한 번 끄면 다시 켜지지 않습니다.</p>
<h2>끝내는 방법</h2><p>메모의 × 단추는 그 메모 창만 닫습니다. 프로그램을 끝내려면 메모 목록의 <em>설정</em>에서 <em>앱 종료 (열린 메모 유지)</em>를 누르세요. 다음에 실행하면 열려 있던 메모가 그대로 나옵니다.</p>
<h2>필요한 환경</h2><p>64비트 Windows 10 또는 Windows 11. 다른 프로그램을 따로 설치할 필요는 없습니다.</p>''')
P('화면 한눈에 보기',f'''<div class="cols"><div class="anno">{img("overview",92,"단추에 번호를 붙인 메모")}{dots}</div><table class="legend">{r1}</table></div><h2>아래쪽 기능바</h2><table class="legend two">{r2}</table>
<p>제목 줄의 빈 곳을 끌면 메모를 옮길 수 있고, 가장자리를 끌면 크기가 바뀝니다.</p>''')
P('글 쓰기와 서식',f'''<div class="cols"><div>{img("format",82,"서식을 넣은 메모")}</div><div><p>글을 드래그해 선택하고 기능바의 단추를 누르면 서식이 적용됩니다. 여러 서식을 함께 쓸 수도 있습니다.</p><ul><li>굵게, 기울임꼴, 밑줄, 취소선은 <strong>작업 항목과 일정표의 글</strong>에도 쓸 수 있습니다.</li><li>웹 주소, 메일 주소, 전화번호는 자동으로 링크가 됩니다. <kbd>Ctrl</kbd>을 누른 채 클릭하면 열립니다.</li></ul></div></div>
<h2>기능바는 쓸 때만 나타납니다</h2><p>다른 화면을 클릭하면 기능바가 사라지고 메모도 그만큼 짧아집니다. 메모를 클릭하면 다시 나타납니다.</p><div class="pair"><figure>{img("overview",66,"기능바가 보이는 메모")}<figcaption>메모를 쓰는 중</figcaption></figure><figure>{img("folded",66,"기능바가 숨은 메모")}<figcaption>다른 화면을 보는 중</figcaption></figure></div>''')
P('작업 항목',f'''<div class="cols"><div>{img("tasks",86,"작업 항목이 있는 메모")}</div><div><p>기능바의 <em>작업 항목 넣기</em>를 누르면 번호가 붙은 할 일 목록이 생깁니다.</p><ul><li><strong>추가</strong>: 제목 오른쪽의 + 단추를 누르거나, 내용을 쓰다가 <kbd>Enter</kbd>를 누릅니다.</li><li><strong>순서 바꾸기</strong>: 번호나 줄 오른쪽 끝의 손잡이를 위아래로 끕니다. 번호는 자동으로 다시 매겨집니다.</li><li><strong>삭제</strong>: 줄의 × 단추를 누릅니다. 제목 오른쪽의 휴지통은 목록 전체를 지웁니다.</li></ul><p>끝낸 일은 글을 선택하고 취소선을 그어 표시할 수 있습니다.</p></div></div>
<h2>작업 항목과 일정표를 통째로 옮기기</h2><p><em>작업 항목</em>이나 <em>일정표</em>라고 적힌 제목 줄을 잡고 위아래로 끄세요. 놓일 자리가 선으로 표시됩니다. 제목 줄을 오른쪽 클릭해 <em>위로 이동</em>, <em>아래로 이동</em>을 눌러도 됩니다.</p>''')
P('일정표',f'''<div class="cols"><div>{img("schedule",86,"연속 일정이 있는 일정표")}</div><div><p>기능바의 <em>일정표 넣기</em>를 누르면 올해 칸이 생깁니다.</p><ul><li><strong>연도 추가</strong>: <em>일정표</em> 제목 오른쪽의 + 단추</li><li><strong>일정 추가</strong>: 연도 오른쪽의 + 단추</li><li>월과 일을 고르면 <strong>날짜순으로 자동 정렬</strong>됩니다.</li></ul><h3>여러 날 이어지는 일정</h3><ol><li>시작 날짜를 고릅니다.</li><li>줄 오른쪽의 <strong>⇥</strong> 단추를 누릅니다.</li><li>나타난 칸에서 종료일을 고릅니다. 며칠간인지는 자동으로 계산됩니다.</li></ol><p>⇥를 다시 누르면 하루 일정으로 돌아갑니다.</p></div></div>
<div class="note"><h3>해를 넘기는 일정</h3><p>위 화면의 신년 휴가처럼 해를 넘기면, 다음 연도 칸에도 점선 줄로 이어서 보입니다. 다음 연도 칸이 있을 때만 보이고, 점선 줄을 누르면 원래 일정으로 갑니다. 원래 일정을 지우면 점선 줄도 사라집니다.</p></div>''')
P('이미지, 그리기, 화면 캡처',f'''<div class="cols"><div>{img("image",80,"이미지를 선택한 메모")}</div><div><p><em>이미지 추가</em>를 누르거나, 이미지 파일을 메모로 끌어다 놓거나, 복사한 이미지를 <kbd>Ctrl</kbd>+<kbd>V</kbd>로 붙여 넣습니다.</p><ul><li><strong>옮기기</strong>: 이미지를 끌어 글의 위나 아래에 놓습니다.</li><li><strong>크기 조절</strong>: 이미지를 클릭하고 테두리의 동그란 점을 끕니다. 꼭짓점은 비율을 유지하고, 변의 점은 한 방향만 바꿉니다.</li><li><strong>더 보기</strong>: 오른쪽 클릭하면 크게 보기, 원래 크기, 자유롭게 띄우기, 저장, 삭제가 있습니다.</li></ul></div></div>
<div class="cols" style="margin-top:7mm"><div>{img("draw",80,"그리기 창")}</div><div><h2 style="margin-top:0">그리기</h2><p>펜 색 10가지와 흰색, 검은색 배경을 고를 수 있습니다. 다 그리고 <em>메모에 추가</em>를 누르면 그린 부분만 메모에 들어갑니다.</p><h2>화면 캡처</h2><p>기능바의 카메라 단추를 누르면 화면이 멈춥니다. <strong>끌면</strong> 고른 영역이, <strong>클릭하면</strong> 그 창 전체가 메모에 들어갑니다. 취소하려면 <kbd>Esc</kbd>를 누르세요.</p></div></div>''')
colors=''.join(f'<figure>{img("color-"+k,54,n)}</figure>' for k,n in [("Ocean","오션"),("Lavender","라벤더"),("Mint","민트"),("Coral","코랄"),("Rose","로즈"),("Mono","모노")])
P('색과 테마',f'''<p>메모 왼쪽 위의 동그라미를 누르면 여섯 가지 색 중에서 고를 수 있습니다. 새 메모의 기본 색은 메모 목록의 <em>설정</em>에서 바꿉니다.</p><div class="grid">{colors}</div>
<div class="cols" style="margin-top:6mm"><div>{img("dark",72,"어두운 테마의 메모")}</div><div><h2 style="margin-top:0">어두운 테마</h2><p><em>설정</em>의 테마에서 <em>밝게</em>, <em>어둡게</em>, <em>Windows 설정</em> 중에 고릅니다. <em>Windows 설정</em>을 고르면 Windows의 밝기 모드를 따라갑니다.</p>{img("menu",58,"메모 색을 고르는 메뉴")}</div></div>''')
P('메모 목록과 설정',f'''<div class="pair"><figure>{img("list",80,"메모 목록")}<figcaption>메모 목록</figcaption></figure><figure>{img("settings",80,"설정 화면")}<figcaption>설정</figcaption></figure></div>
<h2>메모 목록 여는 방법</h2><p>메모의 <em>메뉴</em>에서 <em>메모 목록</em>을 누르거나 <kbd>Ctrl</kbd>+<kbd>H</kbd>를 누릅니다. 프로그램을 한 번 더 실행해도 열립니다.</p><ul><li>메모를 <strong>클릭하면</strong> 그 메모가 화면 맨 앞으로 나옵니다. 닫은 메모도 다시 열립니다.</li><li>위쪽 칸에서 본문, 작업, 일정을 <strong>검색</strong>할 수 있습니다.</li><li>아래쪽의 가운데 단추는 목록을 화면 오른쪽에 고정하고, 톱니바퀴는 설정을 엽니다.</li></ul>
<h3>메모의 출처 기록</h3><p>웹 페이지를 보다가 메모를 쓰거나 화면을 캡처하면 그 페이지나 창의 이름이 메모 아래에 함께 남을 수 있습니다. 이 정보도 PC에만 저장되며, 설정에서 끌 수 있습니다.</p>''')
keys=[("새 메모","Ctrl+N"),("메모 목록","Ctrl+H"),("메모 검색","Ctrl+F"),("메모 닫기","Ctrl+W"),("메모 삭제","Ctrl+D"),("다음 메모 / 이전 메모","Ctrl+Tab / Ctrl+Shift+Tab"),("굵게 / 기울임꼴","Ctrl+B / Ctrl+I"),("밑줄 / 취소선","Ctrl+U / Ctrl+T"),("글머리 기호","Ctrl+Shift+L"),("화면 캡처","Ctrl+Shift+S"),("작업 순서 바꾸기","Alt+↑ / Alt+↓"),("선택한 이미지 삭제","Delete")]
P('단축키와 자주 묻는 질문','<p>단축키는 메모를 클릭한 상태에서 쓸 수 있습니다.</p><table class="keys">'+''.join('<tr>'+''.join(f'<td>{a}</td><td><kbd>{b.replace(" / ","</kbd> / <kbd>")}</kbd></td>' for a,b in keys[i:i+2])+'</tr>' for i in range(0,12,2))+'''</table><h2>자주 묻는 질문</h2>
<h3>메모를 닫았는데 어디로 갔나요?</h3><p>지워진 것이 아닙니다. 프로그램을 다시 실행하거나 <kbd>Ctrl</kbd>+<kbd>H</kbd>로 메모 목록을 열고 그 메모를 클릭하세요.</p>
<h3>삭제한 메모를 되살릴 수 있나요?</h3><p>되살릴 수 없습니다. 남겨 둘 메모라면 삭제하지 말고 × 단추로 닫아 두세요.</p>
<h3>다른 PC에서도 같은 메모를 볼 수 있나요?</h3><p>동기화 기능은 없습니다. PC를 바꿀 때는 프로그램을 종료한 다음 저장 폴더를 새 PC의 같은 위치에 복사하세요. 저장 폴더는 설정의 <em>저장 폴더 열기</em>로 열 수 있고, 위치는 <code>%LOCALAPPDATA%\\StickyMemo</code>입니다.</p>
<h3>프로그램 폴더를 옮겨도 되나요?</h3><p>네. 프로그램을 종료하고 옮긴 다음 새 위치에서 한 번 실행하세요. 자동 실행 위치도 그때 함께 바뀝니다.</p>
<h3>예전 “플로팅 메모”를 쓰고 있었어요</h3><p>같은 프로그램이고 이름만 바뀌었습니다. 플로팅 메모를 종료한 다음 StickyMemo를 실행하면 쓰던 메모와 설정이 그대로 옮겨집니다. 확인한 뒤에 예전 프로그램 폴더를 지우세요.</p>
<h3>프로그램을 지우려면 어떻게 하나요?</h3><p>설정에서 자동 실행을 끄고 프로그램을 종료한 다음 프로그램 폴더를 지우세요. 메모까지 모두 지우려면 위의 저장 폴더도 지웁니다.</p>''')
css='''@page{size:A4;margin:0}*{box-sizing:border-box}body{margin:0;font-family:"Malgun Gothic",sans-serif;color:#22303f;font-size:10.5pt;line-height:1.65;word-break:keep-all;-webkit-print-color-adjust:exact}
.page{width:210mm;height:297mm;padding:19mm 18mm 16mm;position:relative;overflow:hidden;break-after:page}.page:last-child{break-after:auto}
h1{font-size:34pt;line-height:1.2;margin:0;color:#042C53}.title{font-size:20pt;margin:0 0 6mm;color:#042C53;line-height:1.3}h2{font-size:13.5pt;margin:7mm 0 1.5mm;color:#185FA5}h3{font-size:11pt;margin:4.5mm 0 .5mm;color:#042C53}p{margin:0 0 2.5mm}ul,ol{margin:1mm 0 3mm;padding-left:5.5mm}li{margin-bottom:1.5mm}
em{font-style:normal;font-weight:700;color:#185FA5}code{font-family:Consolas,"Malgun Gothic";background:#eef3f8;padding:0 1.2mm;border-radius:1mm}kbd{font-family:inherit;font-size:9.5pt;border:1px solid #b9c6d3;border-radius:1.2mm;padding:0 1.4mm;background:#f6f9fc;white-space:nowrap}
img{display:block;height:auto}.cols{display:flex;gap:7mm;align-items:flex-start}.cols>*{flex:0 0 auto}.cols>*:last-child{flex:1}.pair{display:flex;justify-content:center;gap:10mm;align-items:flex-start}figure{margin:0}figcaption{text-align:center;font-size:9.5pt;color:#5a6978}
.note{background:#E6F1FB;border-radius:3mm;padding:4mm 5mm 2mm;margin:5mm 0}.note h3{margin-top:0}.steps li{margin-bottom:3mm}.grid{display:grid;grid-template-columns:repeat(3,1fr);gap:1mm;justify-items:center}
.cover{padding-top:16mm}.tag{color:#185FA5;font-weight:700}.lead{font-size:13pt;margin:4mm 0 10mm;max-width:140mm}.hero{display:flex;gap:8mm;justify-content:center;align-items:flex-start;background:#E6F1FB;border-radius:6mm;padding:7mm 4mm;margin-bottom:9mm}.three{display:grid;grid-template-columns:repeat(3,1fr);gap:7mm}
.anno{position:relative}.dot,.num{display:inline-block;width:4.6mm;height:4.6mm;line-height:4.6mm;border-radius:50%;background:#D85A30;color:#fff;font-size:7.5pt;text-align:center;font-weight:700}.dot{position:absolute;transform:translate(-50%,-50%)}
table{border-collapse:collapse}.legend td{vertical-align:top;padding:1.4mm 2mm 1.4mm 0;line-height:1.45}.legend span{color:#5a6978;font-size:9.5pt}.two{display:block;column-count:3}.two tbody{display:contents}.two tr{display:flex;break-inside:avoid}
.keys{width:100%}.keys td{border-bottom:1px solid #dbe4ec;padding:1.4mm 1mm}.foot{position:absolute;left:18mm;right:18mm;bottom:8mm;font-size:8.5pt;color:#6b7988;display:flex;justify-content:space-between}'''
h='<!DOCTYPE html><html lang="ko"><meta charset="utf-8"><title>StickyMemo 사용 가이드</title><style>'+css+'</style><body>'
for i,(t,b) in enumerate(pages,1):
    h+=f'<section class="page">{f"<h1 class=title>{t}</h1>" if t else ""}{b}'+(f'<div class="foot"><span>StickyMemo 사용 가이드</span><span>{i}</span></div>' if t else '')+'</section>'
io.open('Guide/guide.html','w',encoding='utf-8').write(h)
