# บันทึกการตัดสินใจ (Decision Log) — MokLingo

## D-001 ชื่อและตัวตนของโปรเจกต์ (2026-12-18)
- **ชื่อ:** **MokLingo** (หมอก *mok* + lingo) — "หมอกคำแปลลอยทับหน้าจอเกม"
- ตรวจชื่อชนบน GitHub แล้ว: `moklingo` ไม่มี repo ใช้ (ผู้เข้าชิงอื่นที่เช็ค: glossveil, veillingo, khamveil, linguamist, glyphveil ก็ว่าง; textveil/inkveil/subloom/miravel/subveil/wordveil/inkmist/mistveil มีคนใช้แล้ว)
- **convention:** repo `moklingo` · exe `MokLingo.exe` · solution `MokLingo.slnx` · namespace `MokLingo.App` / `MokLingo.Core` · ข้อมูลผู้ใช้ `%LOCALAPPDATA%\MokLingo\`

## D-002 Stack (2026-12-18)
- **C# WPF บน .NET 10 LTS** (`net10.0-windows10.0.19041.0`, `SupportedOSPlatformVersion 10.0.19041.0`), **Windows x64 เท่านั้น**
- เหตุผล: งานยากอยู่ฝั่ง Win32/WGC/D3D11/OCR ซึ่ง C# ต่อตรงที่สุด; RAM ต่ำ; single exe; WPF Fluent theme (.NET 10)
- WinForms เปิดใช้เฉพาะ `NotifyIcon` (tray) — WFO0003 ถูก suppress เพราะ DPI คุมผ่าน `app.manifest` (PerMonitorV2)
- ไลบรารี: `Vortice.Direct3D11` 3.9.0 (D3D11 + readback), WinRT projections จาก TFM (`Windows.Graphics.Capture`, `Windows.Media.Ocr`, `Windows.Security.Cryptography`)
- ทางเลือกที่ตัดออก: Tauri v2 (transparent WebView2 + WGC/OCR ใน Rust เสี่ยงและช้ากว่า), Electron (RAM สูง), Python/PySide6 (แพ็กยาก)
- .NET 8 LTS หมด support พ.ย. 2026 → ใช้ .NET 10

## D-003 Providers (2026-12-18)
- เริ่มต้น: **LM Studio** `http://localhost:1235/v1` (ทดสอบจริง: model `google/gemma-4-e4b`) และ **OpenRouter** `https://openrouter.ai/api/v1` (ยังไม่มีคีย์ใน env ระหว่าง P0)
- ใช้ **OpenAI-compatible** เป็นแกน → ครอบคลุม OpenAI / DeepSeek / Ollama (`http://localhost:11434/v1`) ด้วย `baseUrl`
- Anthropic / Gemini: ทำภายหลัง (P2) ถ้าจำเป็น — ไม่บล็อก P1

## D-004 รูปแบบการแปล: Hybrid (2026-12-18)
- ลำดับหลัก: OCR local (`Windows.Media.Ocr` ก่อน) → text LLM แปลเป็นชุด → overlay
- Vision LLM: fallback/manual ("Vision once") — **ปิดอัตโนมัติเป็นค่าเริ่มต้น** เพราะส่งภาพออกคลาวด์
- P0 พบว่า Vision กับ `gemma-4-e4b` ช้า (26.8 วิ) และพิกัดกล่องหยาบ → ต้องใช้โมเดล VL ที่เหมาะ (ยังไม่ทดสอบ OpenRouter)

## D-005 การตรวจจับการเปลี่ยนข้อความ (2026-12-18, ปรับจากผล P0)
- ภาพรวม: **activity gate → OCR poll (จำกัดอัตรา + backoff) → text-hash gate → LLM/cache**
- พารามิเตอร์จาก P0: sample 300 ms; thumbnail 160×90; `DeltaLo = 20`, `DeltaHi = 45`; หน้าต่าง focused 24×14 เซลล์; `HiFocus = 100` (fast path), `HiStableFocus = 100` (persist 2 sample); activity: `meanAbs ≥ 0.3` หรือ `f1lo ≥ 15`
- LLM เรียกเฉพาะเมื่อ text hash เปลี่ยนและไม่ตรง cache; OCR poll ≤ ~2–3 ครั้ง/วิ, ถ้า hash เดิม 3 ครั้งติด → ~0.7 ครั้ง/วิ
- ข้อมูลอ้างอิง: `spike/RESULTS.md` หัวข้อ P0-3

## D-006 Overlay click-through ตลอด + Inspector แยก (2026-12-18)
- Overlay (`WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED`, topmost, transparent) **ไม่รับ mouse/keyboard ตลอดเวลา**
- การดูข้อความต้นฉบับ/คัดลอก/สั่งงาน อยู่ใน **Inspector window** แยก (topmost ปกติ, เปิดด้วย hotkey/tray)
- โหมด Edit (ลาก/แก้กล่อง, ROI) → P2
- Overlay ซ่อนเมื่อเกม minimized หรือไม่ใช่ foreground (ค่าเริ่มต้น) — พิสูจน์ความจำเป็นใน P0

## D-007 ความลับและความเป็นส่วนตัว
- API key เก็บด้วย **DPAPI (CurrentUser)** ใน `%LOCALAPPDATA%\MokLingo\secrets.dat`; `settings.json` ไม่มี key; log ไม่มี key/ภาพ
- Vision (ส่ง screenshot) ปิดเป็นค่าเริ่มต้น; โหมด Ollama/LM Studio = ข้อความ/ภาพไม่ออกจากเครื่อง

## D-008 แผนงาน (อนุมัติ 2026-12-18)
- P0 Spike → P1 MVP (M1–M6) → P2 (RapidOCR, ROI, Glossary UI, Edit mode, Ollama enhanced, history, …) ตามสเปก v0.1
- P0 เสร็จ 2026-12-18 — ผล: **GO** (`spike/RESULTS.md`)

## D-009 Git
- `git init -b main` ใน `F:\Works\overlay-game-translator` (repo ใหม่แยกจาก `translator-game` โดยสิ้นเชิง)
- `spike/` เก็บใน repo แต่ไม่อยู่ใน solution; `spike/out/` (log/ภาพหน้าจอเกม) gitignored

## D-010 สิ่งที่ยังค้าง/open
- OpenRouter API key → ผู้ใช้ใส่ผ่านหน้า Settings (P1) หรือ env สำหรับทดสอบ
- GitHub remote: `https://github.com/jason2071/moklingo.git` (push แล้ว; `main` track `origin/main`)
- RapidOCR (PP-OCR ONNX) ยังไม่ได้ทดลอง — เก็บไว้เป็นงานต้น P2 (หรือ P1 ถ้า Windows OCR ไม่พอ)

## D-011 Overlay renderer — "same-size replacement" (2026-12-18)
- **กฎหลัก (ผู้ใช้กำหนด):** ฟอนต์คำแปลต้องมีขนาดพอ ๆ กับข้อความต้นฉบับที่มันไปแทนที่ — em size เริ่มที่ความสูง glyph-box ของ OCR line (1.0×)
- **ลำดับการแก้เมื่อพอดีไม่ได้:**
  1. พอดี 1 บรรทัดที่ขนาดเดิม → ใช้เลย
  2. ยาวกว่านิด → ย่อพอดี 1 บรรทัด ไม่ต่ำกว่า 72% ของขนาดเดิม (เผื่อ slack 7% เพราะ TextBlock วัดกว้างกว่า FormattedText ได้ 2–4%)
  3. ยังยาว: ข้อความมีช่องว่าง → wrap ≤ 2 บรรทัด การ์ดขยายขึ้นด้านบน; ข้อความไม่มีช่องว่าง (ไทย) → ขยายการ์ดซ้าย/ขวาเท่า ๆ กัน (สูงสุด 2.6×) ให้พอดี
- **การ์ดทึบ 100%** (ไม่ให้ข้อความเดิมทะลุ) + สีพื้นหลัง sample จากวงแหวนรอบกล่อง (median; ใช้เมื่อ std ของ luma ≤ 24) + ตัวอักษรดำ/ขาวตาม contrast; พื้นหลังซับซ้อน → การ์ดดำทึบ ~95% + ตัวขาว
- พิกัด: frame px → DIP ตาม ratio ของ canvas (DPI-independent)
- หลักฐาน: `spike/out/live_screen.png` (live WPF overlay), `annotated_text_200812.png`, `annotated_text_201138.png`
- โค้ดต้นแบบ: `spike/MokLingo.Spike/OverlayText.cs` (จะย้ายเข้า App/Core + unit test ใน P1 M5)

## D-012 LLM batching & parsing resilience (2026-12-18)
- **batch ≤ 10 บรรทัด/คำขอ** — ส่ง 31 บรรทัดทีเดียวโมเดล local ตกหล่น items 18–29 (ได้ 18/31); แบ่ง batch + retry เฉพาะ id ที่ขาด (ครึ่ง batch) → ได้ 31/31 (4 คำขอ, 11.8–14.7 วิ)
- **parser แบบทน:** `JsonDocument` (ทน duplicate keys), dedupe id (เก็บอันหลัง), รับ `items` เป็น array หรือ object, `content` เป็น string หรือ array
- ตรวจ `usage.reasoning_tokens` — โมเดล local อาจเผา reasoning 486–1,419 tokens ทำให้ช้า 8–23 วิ → P1 ต้องลด/ปิด reasoning ถ้าทำได้ + ตั้ง `max_tokens` + ตรวจ `finish_reason`
- แสดงสถานะ "กำลังแปล…" ใน Inspector ระหว่างรอ
