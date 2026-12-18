# P0 Spike — ผลการทดลอง (2026-12-18)

**สรุป: GO** — ผ่านทุกข้อของ P0 บนเครื่องจริงกับเกมเป้าหมาย (`Lust Island Village`, Godot 4) โดยมีข้อค้นพบบางอย่างที่ต้องปรับดีไซน์ P1 (ดูหัวข้อท้ายสุด)

- **เครื่องทดสอบ:** Windows 11 Pro build 26100 · Ryzen 5 5600 · RTX 4070 · จอคู่ 2560×1440 (primary) + 1920×1080 (secondary ที่ x = -1920) · .NET SDK 10.0.400
- **เป้าหมาย:** `F:\Downloads\Lust Island Village\LustIslandVillage.exe` (เปิดด้วย `--windowed --resolution 1280x720`; หน้าต่างจริง 1282×752 รวม title bar, client 1280×720)
- **โค้ด:** `spike/MokLingo.Spike` (ไม่ ship, ไม่อยู่ใน solution)
- **Log ดิบ + ภาพ:** `spike/out/` (gitignored — มีภาพหน้าจอเกม ไม่ควร commit ขึ้น public repo)

## วิธีรันสไปก์

```powershell
dotnet build spike/MokLingo.Spike/MokLingo.Spike.csproj
$exe = "spike\MokLingo.Spike\bin\Debug\net10.0-windows10.0.19041.0\MokLingo.Spike.exe"

# P0-1/2/3: WGC + overlay click-through + diff (ไม่ OCR)
& $exe --target LustIslandVillage.exe --seconds 12 --overlay --foreground --hide-console --out spike/out --log spike/out/run.log

# P0-4: end-to-end OCR -> LLM (LM Studio) -> overlay
& $exe --target LustIslandVillage.exe --seconds 30 --overlay --ocr --llm --dump --foreground --hide-console `
       --hi-focus 100 --hi-stable 100 --out spike/out --log spike/out/e2e.log

# Vision-only
& $exe --target LustIslandVillage.exe --seconds 30 --vision --dump --out spike/out --log spike/out/vision.log

# ตัวเลือกที่มี: --endpoint <url> --model <id> --click "x,y" --click-delay <ms> --dump-every --list
```

`--click "x,y"` คือพิกัดใน **frame ของ WGC** (มุมซ้ายบนของ frame = มุมซ้ายบนของ `DWMWA_EXTENDED_FRAME_BOUNDS`); สไปก์คลิกด้วย `SetCursorPos` + `mouse_event`

---

## P0-1 — WGC จับภาพหน้าต่างเกม: ผ่าน

| ตัวชี้วัด | ผล |
|---|---|
| Frame size | 1282×752 = `DWMWA_EXTENDED_FRAME_BOUNDS` เป๊ะ (ไม่ใช่ client 1280×720, ไม่ใช่ `GetWindowRect` ดิบ) |
| Frame rate ที่ส่งเข้า callback | ~58 fps (`framesSeen=862` ใน 14.7 วิ), `maxFrameGap=32 ms` ระหว่างเล่นปกติ |
| Overlay ถูกจับไปใน frame ไหม | **ไม่** — ภาพที่ dump ระหว่าง overlay แสดงอยู่ (เส้นขอบ magenta + การ์ดทดสอบ) ไม่มี overlay ติดมา |
| Resize / minimize / restore | `Recreate` pool เมื่อ `ContentSize` เปลี่ยน: recreates = 1…5 ตามจำนวนครั้งที่ย่อ/ขยาย; minimize → frame หยุด (ค้างที่ 473), restore → กลับมาปกติ |
| ระหว่าง minimize | `maxFrameGap = 2547 ms` (ตรงกับช่วงที่ย่อหน้าต่าง) |

**API ที่ใช้ได้จริง (บันทึกไว้กันหลง):**
- `RoGetActivationFactory("Windows.Graphics.Capture.GraphicsCaptureItem", IID_IGraphicsCaptureItemInterop)` → `CreateForWindow(hwnd, IID_IGraphicsCaptureItem, out item)`
  - **ห้ามใช้ `typeof(GraphicsCaptureItem).GUID`** — CsWinRT ให้ค่าอื่น ทำให้ได้ `E_NOINTERFACE`; ต้องใช้ `79C3F95B-31F7-4EC2-A464-632EF5D30760`
- `GraphicsCaptureItem.FromAbi(itemPtr)` (ไม่ต้อง Release pointer ต่อ)
- D3D11 device (`Vortice.Direct3D11` 3.9.0, `BgraSupport`) → `IDXGIDevice` → `CreateDirect3D11DeviceFromDXGIDevice` → `WinRT.MarshalInterface<IDirect3DDevice>.FromAbi`
- `Direct3D11CaptureFramePool.CreateFreeThreaded(device, B8G8R8A8UIntNormalized, 2, size)`; `session.IsCursorCaptureEnabled = false`; `item.Closed` แจ้งเมื่อหน้าต่างปิด
- อ่านพิกเซล: `frame.Surface` → `WinRT.CastExtensions.As<IDirect3DDxgiInterfaceAccess>(surface)` (เรียกแบบ qualify เพราะชนกับ `SharpGen.Runtime.MemoryHelpers.As<T>`) → `GetInterface(IID_ID3D11Texture2D)` → `new ID3D11Texture2D(ptr)` → `CopyResource` ลง staging texture → `Map(Read)` อ่านทีละแถวตาม `RowPitch`
- `GraphicsCaptureSession.IsBorderRequired` ไม่มีใน projection ของ TFM `19041` (ข้ามไป; ไม่กระทบภาพช่วงทดสอบ)

## P0-2 — Overlay transparent + click-through + ตามหน้าต่าง: ผ่าน

- **Extended style ที่ได้:** `0x080800A8` = `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST` (WPF `AllowsTransparency=True, WindowStyle=None, Topmost=True, ShowActivated=False, ShowInTaskbar=False` + เติม 3 บิตผ่าน `SetWindowLongPtr`)
- **Click-through (objective check):** `WindowFromPoint` ที่ 5 จุดในกรอบเกม ขณะ overlay แสดงอยู่ → คืน HWND ของเกม **5/5** (ไม่ใช่ overlay)
- **Click-through (real click):** ยิงคลิกด้วย `mouse_event` ผ่าน overlay ไปที่ปุ่ม Settings → เกมเปลี่ยนเป็นหน้า Settings จริง → ยืนยันว่าคลิกทะลุถึงเกม
- **การติดตามหน้าต่าง** — `target = overlay` ตรงกันทุกบรรทัดของ log:

| เหตุการณ์ | target rect | overlay rect | frame | recreates |
|---|---|---|---|---|
| เริ่ม | (712,130) 1282×752 | = | 1282×752 | 0 |
| `MoveWindow(100,100,1000,600)` | (107,100) 986×593 | = | 986×593 | 1 |
| ย้ายไปจอซ้าย `MoveWindow(-1500,100,1100,700)` | (-1493,100) 1086×693 | = | 1086×693 | 2 |
| minimize | (-31993,-32000) 146×28 | overlay ถูกซ่อน (frame หยุด) | 1086×693 (ค้าง) | 2 |
| restore | (-1493,100) 1086×693 | = | 1086×693 | 4 |
| resize กลับ | (719,130) 1268×745 | = | 1268×745 | 5 |

- **Foreground:** `SetForegroundWindow` จากโปรเซสพื้นหลังถูกปฏิเสธเงียบ ๆ → ใช้ทริกกด ALT สังเคราะห์ (`keybd_event` down/up) ก่อนเรียก → สำเร็จ (`fgIsTarget=True`); ถ้าผู้ใช้สลับไปหน้าต่างอื่น overlay ยังอยู่ (spike ยังไม่ซ่อน) — ยืนยันว่ากฎ "แสดงเฉพาะเมื่อเกมเป็น foreground" ในสเปกจำเป็นจริง
- **DPI/หลายจอ:** primary 2560×1440 + secondary 1920×1080 (negative coords) — พิกัด overlay เป็น physical pixels ตรงกับ ext bounds ทุกครั้ง, การ์ดข้อความไทยใน overlay อ่านได้ (frozen frame PNG ที่ได้จาก overlay แสดงผลถูกต้อง)

## P0-3 — ตรวจจับการเปลี่ยนข้อความ (calibration): ผ่าน (พร้อมปรับดีไซน์)

**ปัญหาที่พบ:** metric แบบ `meanAbs` / `changedRatio` ใช้ไม่ได้กับเกมนี้ เพราะฉากเมนูหลักมีคลื่นน้ำอนิเมชัน → `meanAbs ≈ 1.4–2.2`, `changed ≈ 30–220` ตลอดเวลา (trigger ทุก sample ถ้าใช้ threshold ต่ำ) — ยืนยันความเสี่ยงที่ระบุในสเปก

**metric ที่ใช้ได้จริง:** thumbnail luminance 160×90 → นับเฉพาะเซลล์ที่ delta > ระดับสูง (`HiDelta = 45`) แล้วหา **ค่าสูงสุดในช่วงหน้าต่าง 24×14 เซลล์** ("focused change") แบบ single-frame (`f1hi`) และแบบ persist 2 sample (`sHi`)

| สถานการณ์ | meanAbs | f1hi (Δ>45, 1 เฟรม) | sHi (Δ>45, persist) | ผลกับ threshold `HiFocus=100, HiStable=100` |
|---|---|---|---|---|
| หน้า Settings นิ่งสนิท | 0.00 | 0 | 0 | idle ตลอด ✓ |
| เมนูหลัก + คลื่นอนิเมชัน (idle 22 วิ) | 1.4–2.2 | **0–25** | **0–69** | **0 false trigger** (worker ได้ 1 snapshot = เฟรมแรกเท่านั้น) |
| คลิกเปลี่ยนหน้าเต็มจอ (Settings→เมนู / เมนู→Settings) | 129–131 | **336** | — | trigger ทันทีใน sample เดียว ✓ |
| hover ปุ่ม (Settings ถูกไฮไลต์แดง) | 5.17 | 132 | — | trigger (ยอมรับได้; text hash กันไม่ให้ยิง LLM ซ้ำ) |
| fade/เปลี่ยนเฉพาะบางส่วน | — | — | ต้อง ≥100 | ยังไม่ครอบคลุมเคสเปลี่ยนข้อความเล็กน้อยบนพื้นอนิเมชัน |

**ข้อจำกัดสำคัญ:** การเปลี่ยนข้อความ *เล็ก ๆ* (เช่น บทสนทนาเปลี่ยน 1 บรรทัด) บนพื้นหลังอนิเมชันอาจให้ `f1hi/sHi` ไม่ถึง 100 → **P1 ต้องใช้กฎเปลี่ยนเป็น:**
1. **Activity gate** (ถูกมาก): `meanAbs ≥ 0.3` หรือ `f1lo ≥ 15` → มีอะไรขยับ
2. **OCR poll แบบจำกัดอัตรา** (≤ ~2–3 ครั้ง/วิ; ถ้า text hash เดิมติดกัน 3 ครั้ง → ถอยเป็น ~0.7 ครั้ง/วิ) — OCR ราคาถูก (29–73 ms) จึง poll ได้
3. **Text-hash gate:** LLM เรียกเฉพาะเมื่อข้อความ OCR เปลี่ยน (และไม่ตรงกับ cache)
4. ใช้ `f1hi ≥ 100` เป็น **fast path** ให้ trigger OCR ทันทีเมื่อเปลี่ยนหน้าจอ/พาเนลใหญ่

ต้นทุน OCR ถ้า poll 1 ครั้ง/วิ ≈ 3–7% ของ 1 คอร์ (จาก 29–73 ms ต่อเฟรม 1268×745)

## P0-4 — OCR → LLM → overlay (end-to-end) + Vision: ผ่าน (มีข้อจำกัดที่ต้องแก้ใน P1)

**OCR: `Windows.Media.Ocr` (en-US)**
- language pack ที่ติดตั้ง: **en-US เท่านั้น** (`AvailableRecognizerLanguages = en-US`); `MaxImageDimension = 10000` บนเครื่องนี้
- Latency: **29–73 ms** ต่อเฟรม 1268×745 (ทั้งหน้า Settings 33 บรรทัด = 29 ms)

**คุณภาพ OCR:**
- เมนูหลัก: อ่านปุ่มได้ครบ 5/5: `New Game`, `Continue`, `Memories`, `Settings`, `Quit` + `English`; อ่าน title ได้บางส่วน; โลโก้สไตล์ตัวเขียน (`Lust Island Village`) และ `Horny Waifus` อ่านผิด (`Horoy Waifus>`, `. HgVpy wafters`)
- หน้า Settings (33 บรรทัด): อ่านถูกเกือบหมด — `Settings, Display, Fullscreen, Borderless, Windowed, Fill Sides, Sound, Sound Effects, Voice, Videos, Language, English, Text, Text Speed, Voice Speed, Auto Mode, Auto-Advance, Auto-Press Action, ON, OFF, 100%`; พลาด/เพี้ยน: `Music→"M usic"`, `All→"AU"`, `2.00×→"2 .oox"`, `1.00×→"I.oox"`, `Close Esc→"Close 1 E?"`
- ปุ่มภาษาญี่ปุ่น/จีน/เกาหลี/รัสเซีย → ขยะ (`PycCKM?`, `a*?E`, `pyccK"i`) — **ต้องกรองใน P1**

**LLM: LM Studio (OpenAI-compatible) — `http://localhost:1235/v1`, model `google/gemma-4-e4b`** (`/api/v0/models` ระบุ `type=vlm`, context 131k)

| การทดสอบ | ผล |
|---|---|
| แปล 11 บรรทัด (เมนู) ครั้งแรก (cold — รวมโหลดโมเดล) | 14.23 s, 368 tokens (reasoning 0) |
| แปล 11 บรรทัด (warm) | **1.65–2.13 s**, 318–369 tokens |
| แปล 33 บรรทัด (หน้า Settings, warm) | **23.36 s** — 2,237 tokens โดยเป็น **reasoning 1,419 tokens** → ต้องคุม |
| `/v1/models` | บางครั้งช้า ~2.1–2.3 s (ทำให้ worker/overlay เริ่มช้าในสไปก์) |

**คุณภาพคำแปล (ตัวอย่าง):** `New Game → เกมใหม่`, `Continue → ดำเนินการต่อ`, `Memories → ความทรงจำ`, `Settings → ตั้งค่า`, `Quit → ออก`, `Sound Effects → เสียงประกอบ`, `Text Speed → ความเร็วข้อความ`, `Auto Mode → โหมดอัตโนมัติ`, `Auto-Press Action → กดปุ่มอัตโนมัติ` — อ่านเข้าใจได้ดีในบริบทเมนู

**Overlay renderer — same-size replacement (กฎที่ทดสอบแล้วในสไปก์, ตามที่ผู้ใช้กำหนด):**
- **ขนาดฟอนต์ = ขนาดข้อความต้นฉบับ:** em size เริ่มที่ความสูง glyph-box ของ OCR line (1.0×) → คำแปลสั้น/พอดีได้ขนาดเท่าต้นฉบับทันที (เช่น 17–24 DIP แทนที่จะเป็น 10 DIP ของสไปก์แรก)
- **ถ้าพอดีไม่ได้ค่อยแก้:** ① ยาวกว่านิด → ย่อให้พอดี 1 บรรทัด (ไม่ต่ำกว่า 72% ของขนาดเดิม + slack 7% กัน TextBlock วัดกว้างกว่า FormattedText) ② ยังยาวและมีช่องว่าง → wrap ≤ 2 บรรทัด การ์ดขยายขึ้นด้านบน ③ คำเดียวไม่มีช่องว่าง (ไทย) → ขยายความกว้างการ์ดซ้าย/ขวาเท่า ๆ กัน (สูงสุด 2.6×) ให้พอดี
- **สี:** sample วงแหวนรอบกล่อง (median) → ถ้า std ของ luma ≤ 24 (พื้นเรียบ) ใช้สีนั้นเป็นการ์ดทึบ + เลือกตัวอักษรดำ/ขาวตาม contrast → เนียนกับปุ่ม/พาเนลเดิม (ปุ่มครีม → ครีม+ดำ, ปุ่มแดง Continue → แดง+ขาว, พาเนลน้ำเงินเข้ม → น้ำเงิน+ขาว); ถ้าพื้นหลังซับซ้อน (std > 24 เช่นข้อความบนภาพ/น้ำ) → การ์ดดำทึบ ~95% + ตัวขาว
- **ยืนยันด้วยภาพ:** live overlay ที่จับจากหน้าจอจริง (`spike/out/live_screen.png` — WPF overlay composited ทับเกม: หน้า Settings ครบ 31 บรรทัด), เมนูหลัก (`annotated_text_200812.png`), Settings (`annotated_text_201138.png`)
- ข้อจำกัดที่เห็น: `ON` ถูกแปลเป็น `ปิด` (คุณภาพโมเดล ไม่ใช่ renderer), `All → "AU"` ทำให้ข้อความยาวในกล่องแคบ (แก้ด้วย OCR filter ใน P1); ข้อความยาวมากในกล่องแคบมากอาจยังต้อง trim

**Vision (gemma-4-e4b):** เรียกได้ (VLM), ได้ JSON ตรง schema, 15 boxes
- Latency **26.8 s** ต่อ 1 เฟรม (2,411 tokens; reasoning 1,423)
- **พิกัดกล่องไม่แม่น:** เช่น `New Game` อยู่จริง x≈890–1140 px แต่กล่องที่ได้ x=641–897 px (เหมือนโมเดล normalize เป็นสี่เหลี่ยมจัตุรัส), ข้อความ CJK → `"???"`; confidence เป็น 0.0 ทั้งหมด
- สรุป: **ใช้เป็น fallback เฉพาะเมื่อใช้โมเดล VL ที่เก่งเรื่อง grounding (เช่นผ่าน OpenRouter) หรือ prompt/เทคนิคดีขึ้น** — hybrid text path ยังเป็นเส้นทางหลัก

**ทรัพยากร (Debug build + สไปก์):** working set 165–217 MB, process CPU 2.6–6.2 s ตลอด 13–43 วิ (≈ 15–19% ของ 1 คอร์เฉลี่ย รวม WGC+diff+overlay; ยังไม่ใช่ Release build) — เป้า P1 `< 120 MB idle` ต้องวัดกับตัวจริงหลังลดของฟุ่มเฟือย

---

## สิ่งที่พลาดและวิธีแก้ (กันเสียเวลาซ้ำ)

| อาการ | สาเหตุ | ทางแก้ |
|---|---|---|
| `InvalidCastException: No such interface supported` ตอนสร้าง capture item | ใช้ `typeof(GraphicsCaptureItem).GUID` เป็น IID | ใช้ `79C3F95B-31F7-4EC2-A464-632EF5D30760` |
| `As<IDirect3DDxgiInterfaceAccess>()` compile กำกวม | ชนกับ `SharpGen.Runtime.MemoryHelpers.As<T>` | `WinRT.CastExtensions.As<T>(surface)` |
| `--click 1013,607` ไม่ทำงานใน PowerShell | `1013,607` ถูกมองเป็น array → สองอาร์กิวเมนต์ | ใส่ quote: `--click "1013,607"` |
| `SetForegroundWindow` ไม่เปลี่ยน foreground | โปรเซสพื้นหลังไม่มีสิทธิ์ | ALT-tap สังเคราะห์ก่อนเรียก (หรือผู้ใช้ Alt-Tab เอง); แอปจริงต้องไม่พึ่งการแย่ง focus |
| overlay ตรงกรอบไม่พอดี | คิดจาก `GetWindowRect` / client rect | ใช้ `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` และจับคู่ frame size ของ WGC |
| diff trigger ทุก sample บนเมนู | คลื่นน้ำอนิเมชัน | focused + persistent change ที่ delta > 45 (ดู P0-3) |
| LLM 23 วิ กับ 33 บรรทัด | โมเดลเผา reasoning 1,419 tokens | จำกัด batch ≤ ~10–12 บรรทัด, ปิด/ลด reasoning ถ้า provider ทำได้, กรองบรรทัดขยะก่อนส่ง |
| หน้า Settings ส่งบรรทัดขยะไปแปล | OCR อ่าน CJK/สัญลักษณ์เพี้ยน | กรอง: สัดส่วน non-ASCII, ความยาวขั้นต่ำ, สัดส่วนตัวอักษร, ignore-list ต่อเกม |
| overlay เริ่มช้า 2+ วิ | `GET /models` บล็อก startup | ดึง model list แบบไม่บล็อก capture; cache ชื่อโมเดล |
| LLM ตอบ JSON มี key ซ้ำ (`id` ซ้ำ) → `JsonNode.Parse` โยน exception, คำแปลหายทั้งชุด | JsonNode เข้มเรื่อง duplicate keys | ใช้ `JsonDocument` + dedupe id (เก็บอันหลัง) + รับ items เป็น object map + content แบบ array |
| ส่ง 31 บรรทัดทีเดียว → โมเดลตกหล่น items 18–29 (ได้ 18/31, 869 tokens) | local model ลืมรายการเมื่อ request ยาว | batch ≤ 10 บรรทัด + ตรวจ missing แล้ว retry ครึ่ง batch → ได้ **31/31** (4 คำขอ, 11.8–14.7 วิ) |
| ข้อความไทยถูก trim เป็น "…" ทั้งที่ควรพอดี | TextBlock วัดกว้างกว่า FormattedText ~2–4% | คิด fs ด้วย slack 0.93 + ตรวจ ≤ 0.97×availW |
| ข้อความถูก clip ด้านซ้ายใน annotated dump | `FormattedText` ไม่ได้ตั้ง `MaxTextWidth` → `TextAlignment.Center` จัดกึ่งกลางรอบ origin | ตั้ง `MaxTextWidth = availW` ทุกครั้งที่วาด + วาดที่ `card.X + PadX` |
| "ทั้งหมด" ในการ์ดกล่อง "AU" กว้าง 20 px ถูกตัด | คำไทยไม่มีช่องว่างให้ wrap | ขยายการ์ดแนวนอนสองข้างเท่า ๆ กัน (offsetX) ให้พอดี |

## ผลต่อดีไซน์ P1 (ปรับจากสเปกเดิม)

1. **Change detector:** activity gate → OCR poll (rate-limited + backoff) → text-hash gate → LLM; `f1hi ≥ 100` เป็น fast path; เก็บ `sHi ≥ 100` ไว้จับ fade/พาเนล
2. **OCR filter:** ตัดบรรทัดขยะ (non-ASCII > ~20–30%, ตัวอักษร < 3, ตัวเลข/สัญลักษณ์ล้วน), ยุบช่องว่างผิด (`M usic`), เก็บ ignore-list ต่อเกม; ควรทดลอง **RapidOCR (PP-OCR ONNX)** เทียบใน P1 เพื่อความแม่นกับฟอนต์เกม/โลโก้ + รองรับ JA/ZH ในอนาคต
3. **LLM batching & parsing:** batch ≤ 10 บรรทัด/คำขอ + retry เฉพาะ id ที่ขาด (ครึ่ง batch) + parser แบบทน (JsonDocument, duplicate keys/ids, items เป็น object, content เป็น array) + กำหนด `max_tokens`, ลด/ปิด reasoning ถ้าทำได้ (พบ reasoning 486–1,419 tokens ทำให้ช้า 8–23 วิ), ตรวจ `finish_reason`; แสดงสถานะ "กำลังแปล…" ใน Inspector
4. **Overlay renderer — same-size replacement (ดูหัวข้อด้านบน):** ฟอนต์เริ่มเท่าขนาดต้นฉบับ → ย่อ ≥ 72% → wrap 2 บรรทัด (มีช่องว่าง) / ขยายการ์ดแนวนอน (คำเดียว); การ์ดทึบสี sample จาก frame (fallback ดำทึบ); map พิกัด `frameW/H → canvas DIP` ตาม ratio; ซ่อนเมื่อ minimized / ไม่ใช่ foreground; ย้าย logic เข้า `MokLingo.App`/`Core` พร้อม unit test ของ `Fit` (same size / shrink / wrap / grow)
5. **Startup:** สร้าง overlay/WGC ก่อน แล้วค่อย resolve model async; เก็บ endpoint/model config
6. **Vision:** คงเป็น fallback/manual; ต้องทดสอบกับโมเดล VL ที่เหมาะ (OpenRouter) — ยังไม่ได้ทดสอบใน P0
7. **Foreground rule:** จำเป็นจริง — ซ่อน overlay (และหยุด capture ได้) เมื่อเกมไม่ใช่ foreground

## สิ่งที่ยังไม่ได้ทดสอบ (ติดตามใน P1/P2)

- OpenRouter (ไม่มีคีย์ใน env ขณะทดสอบ), Anthropic, Gemini, RapidOCR, Ollama (ใช้ OpenAI-compatible เดียวกัน)
- เกมแบบ exclusive fullscreen, HDR, หน้าต่าง elevated/admin
- ฉากเกมจริง (บทสนทนา/เกมเพลย์) — P0 ทดสอบเฉพาะเมนูหลัก + หน้า Settings
- เล่นจริงต่อเนื่องนาน ๆ (memory leak, CPU steady-state), Release build build size
- ฟอนต์ไทยแบบต่างๆ และข้อความยาวหลายบรรทัดบน overlay

## Artifacts (local, gitignored — `spike/out/`)

- `p0_2.log`, `p0_3.log`, `p0_4.log`, `p0_5.log` — capture / overlay / diff calibration
- `p0_6.log`, `p0_7_warm.log` — OCR+LLM (เมนู, cold/warm)
- `p0_8_vision.log` — vision-only
- `p0_10_track.log` — move/resize/minimize/restore/multi-monitor
- `p0_11_settings.log`, `p0_12_settings_static.log`, `p0_13_settings.log` — OCR+LLM บนหน้า Settings
- `p0_14_font.log`, `p0_15_font_settings.log`, `p0_16_font_settings2.log`, `p0_19_live.log`, `p0_20_live.log` — renderer same-size, batching, live overlay
- `annotated_text_200812.png`, `annotated_text_201138.png`, `live_screen.png` — ภาพผลลัพธ์ renderer ใหม่ (ตรวจด้วยตา)
- `annotated_text_*.png`, `frame_*.png` — ภาพผลลัพธ์อื่น ๆ สำหรับตรวจด้วยตา
