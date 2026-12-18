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

## D-013 หน้าตั้งค่าและจัดการ (P1 M1, 2026-12-18)
- **แอป WPF เดี่ยว** (`MokLingo.exe`, v0.2.0): พาเลตต์/ปุ่ม/ListBox สไตล์ของเราเอง (ไม่พึ่ง resource ของ theme) — เดิมธีมเข้ม `ThemeMode="Dark"` ต่อมาเปลี่ยนเป็น **ธีมสว่าง `ThemeMode="Light"` (ดู D-018)**; tray icon วาดในโค้ด (ไม่มีไฟล์ .ico), single-instance mutex, เริ่มแบบ `--tray` ได้
- **7 หน้า**: ทั่วไป · ผู้ให้บริการ AI · การแปล & Engine · Overlay (preview สด) · คำศัพท์เฉพาะ (Glossary) · ปุ่มลัด · ข้อมูล & เกี่ยวกับ
- **โมเดลข้อมูล** อยู่ที่ `MokLingo.Core/Settings/AppSettings.cs` (ObservableObject + System.Text.Json); `SettingsStore` เขียนแบบ atomic (temp + move), ไฟล์เสีย/ไม่มี → ค่าเริ่มต้น; `Normalize()` clamp ค่า + คืน preset providers
- **คีย์ API**: `SecretStore` (App) เข้ารหัสทั้งก้อนด้วย DPAPI CurrentUser (entropy "MokLingo.Secrets.v1") → `secrets.dat`; key ต่อ provider = `provider.{Id}.apiKey`; ทดสอบแล้วว่าไฟล์ไม่มี plaintext และโหลดกลับได้หลัง restart
- **ทดสอบผู้ให้บริการ**: ปุ่ม "ทดสอบ & ดึงรายการโมเดล" เรียก `GET {baseUrl}/models` จริง (timeout 10 วิ, แสดงข้อความ error ภาษาไทยตามสถานะ เช่น 401 / เชื่อมต่อไม่ได้), เติม model ที่ว่างให้อัตโนมัติเมื่อมีโมเดลเดียว (ทดสอบกับ LM Studio: 2 โมเดล, ~2.1 วิ)
- **Validation ก่อนบันทึก** (`SettingsSession.Validate`): provider ต้องมี + Base URL ถูกต้อง + id ไม่ซ้ำ, ต้องมี default text provider ที่เปิดใช้และมีโมเดล, โหมด vision ต้องมี default vision, hotkeys ถูกแก้ให้เป็นรูปแบบมาตรฐาน/ตรวจซ้ำ/ตรวจปุ่ม, สี hex — ถ้าไม่ผ่านแสดง MessageBox + footer แดง และไม่เขียนไฟล์
- **Glossary ในหน้าตั้งค่า**: เพิ่ม/แก้/ลบ/เปิด-ปิด, กรองตามเกม, นำเข้า/ส่งออก CSV (UTF-8 BOM, รองรับ quote) — เก็บใน `settings.json` ชั่วคราว (ดู D-014)
- **Overlay preview**: `Controls/OverlayPreview` วาดตัวอย่าง 4 แถบ (ปุ่มครีม/แดง/พาเนลเข้ม/พื้นหลังซับซ้อน) ด้วย `Rendering/OverlayText` + พารามิเตอร์จาก `OverlaySettings` (font, scale, shrink floor, min/max, padding, radius, opacity, sample bg, fallback/text color) → preview ตรงกับกฎ D-011
- **ข้อจำกัดที่ยังเป็น placeholder (ตั้งใจ)**: Start with Windows (disabled), การลงทะเบียน hotkey จริง, การใช้ค่า Engine ใน pipeline — จะต่อใน M2–M5
- **หน้าจอ**: `docs/screenshots/01-general.png` … `07-about.png`
- **ทดสอบ UI**: ใช้ UI Automation (ไม่ต้องแย่ง focus) — nav, toggle checkbox (preview เปลี่ยนตาม), fetch models, paste API key ผ่าน Ctrl+V, บันทึก, เพิ่ม glossary, validation error, restart แล้วค่า/คีย์ยังอยู่ ✓

## D-014 Glossary เก็บใน settings.json (เปลี่ยนจากสเปกเดิม)
- สเปกเดิมระบุตาราง `glossary` ใน `cache.db` (SQLite) — ตอนนี้เก็บเป็นลิสต์ใน `settings.json` ก่อน เพราะแก้/สำรอง/ย้ายเครื่องง่าย และยังไม่มี cache
- เมื่อทำ cache (M4): cache key ยังใช้ `glossary_hash` (hash ของ terms ที่ enabled ต่อเกม) เหมือนเดิม — ถ้าจะย้ายเข้า SQLite ค่อยทำ migration ตอนนั้น
## D-015 ตัวเลือกรายการโมเดลแบบเรียงชื่อ + ค้นหา (2026-12-18, ตาม feedback ผู้ใช้)
- **ปัญหา:** /models ของ OpenRouter คืน 472 รายการเรียงตามลำดับดิบใน DB (ชื่อมี prefix provider เช่น `Anthropic: Claude …`) — ComboBox ธรรมดาเลื่อนหายากมาก
- **Core — `ModelCatalog` (unit-test ได้):**
  - `ModelInfo(Id, Name, ContextLength, Created)` + `DisplayName` (ใช้ Name ถ้ามี เช่นชื่อ OpenRouter; ไม่งั้นใช้ Id) + `ContextText` (เช่น `1M ctx`, `262.1K ctx`)
  - `ParseOpenAiModels(json)`: อ่าน id/name/context_length/architecture.output_modalities — ตัดโมเดลที่ output ไม่มี "text"; ถ้าไม่มี modality metadata (LM Studio/Ollama) ตัด id ที่มีคำว่า embed/whisper/tts; dedupe ตาม id
  - `SortForDisplay`: เรียงตาม DisplayName (case-insensitive) แล้วตาม Id → ชื่อ OpenRouter ที่ขึ้นต้นด้วย provider ทำให้จัดกลุ่มตาม provider เอง
  - `Filter(models, query)`: ค้นหาแบบหลายคำ (ทุกคำต้องเจอในชื่อหรือ id, ไม่สนตัวพิมพ์) เช่น `gemini flash`, `DEEPSEEK/deepseek-v4`
- **UI (ProvidersPage):** เปลี่ยน ComboBox เดิมเป็น TextBox (พิมพ์ id เองได้) + ปุ่ม `เลือกจากรายการ (N)` → เปิด **panel ฝังในหน้า** (ไม่ใช้ Popup): ช่องค้นหา (มี placeholder), ข้อความ `ทั้งหมด/พบ X จาก Y โมเดล · เรียงตามชื่อ`, ListBox แบบ virtualization (232px) แสดงชื่อ + id + context length
  - หลัง fetch สำเร็จ: ถ้ามีโมเดลเดียว → เลือกให้อัตโนมัติ (LM Studio → google/gemma-4-e4b); ถ้ามีหลายโมเดลและยังไม่มีโมเดล → **เปิด panel ให้เลย** + เลื่อนให้เห็นทั้ง panel (BringIntoView หลัง focus/layout) + โฟกัสช่องค้นหา
  - ใช้ได้ทั้งโมเดลข้อความและ Vision (ปุ่มแยกกัน); เลือกแล้ว panel ปิด + แสดง `DisplayName · context` ใต้ช่อง; จำรายการโมเดลที่ดึงไว้ใน memory ต่อ provider (สลับ provider ไม่ต้อง fetch ซ้ำ)
  - Accessibility: `AutomationProperties.Name` ของ ListBoxItem = DisplayName; `ProviderConfig.ToString()` = Name (ชื่อ provider ใน UIA/screen reader อ่านออก)
- **ProviderTester:** timeout 10 → 15 วิ; ข้อความ success เป็น "เชื่อมต่อสำเร็จ • N โมเดลข้อความ (เรียงตามชื่อ)"
- **Save:** `SaveWithFeedback` reload เฉพาะหน้า Overlay + Hotkeys (ที่ข้อความถูก normalize ตอนบันทึก) — หน้าอื่นคงสถานะ UI (ผลทดสอบเชื่อมต่อ, รายการที่เปิดอยู่)
- **ทดสอบจริง:** OpenRouter → "472 โมเดลข้อความ (เรียงตามชื่อ) • 132–153 ms" (ไม่ต้องใช้คีย์), ค้นหา `claude` → "พบ 38 จาก 472", เลือก `anthropic/claude-fable-5` → บันทึก → settings.json ถูกต้อง; LM Studio → 1 โมเดล (ตัด embedding ออก) เลือกอัตโนมัติ; unit tests ModelCatalog 10 เคส (รวมทั้งหมด 31 tests)
- **ภาพ:** `docs/screenshots/08-model-picker.png` + อัปเดต `02-providers.png`
## D-016 แก้ validation ที่ผูกข้าม provider (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** ตั้ง OpenRouter (คีย์ + เลือกโมเดล) แล้วกดบันทึก → ถูกบล็อกด้วยข้อความ "ยังไม่ได้ระบุโมเดลของ ""LM Studio (เครื่องนี้)"" …" ทั้งที่ผู้ใช้ไม่ได้แตะ LM Studio — เพราะ preset LM Studio ถูกตั้งเป็นผู้ให้บริการเริ่มต้นตั้งแต่แรกและยังไม่มีโมเดล
- **แก้ 4 ส่วน:**
  1. `SettingsSession.Validate()` เหลือ blocking เฉพาะ input ที่ผู้ใช้พิมพ์ผิดเอง: Base URL ของ provider ที่ **เปิดใช้**, id ซ้ำ, hotkey ผิดรูปแบบ/ซ้ำ, สี hex — เรื่อง "ยังไม่พร้อมแปล" (default ไม่มีโมเดล / ไม่มีคีย์ / ไม่มี default / โหมด Vision ไม่มี vision default) ย้ายไป `Warnings()` → บันทึกผ่าน + footer สีเหลือง "บันทึกแล้ว • HH:mm:ss — ยังไม่พร้อมแปล: …" (tooltip = รายการเต็ม) + เขียน log
  2. `ProvidersPage.MaybePromoteTextDefault`: เมื่อผู้ใช้กำหนดโมเดลให้ provider ใด (เลือกจากรายการ / พิมพ์ id เอง / auto-pick ตอน fetch) และ default เดิมยังไม่พร้อม (ไม่มีโมเดล/ถูกปิด/ไม่มี) → provider นั้นเป็น default text (และ default vision ถ้ายังไม่มีตัวที่ใช้ได้) อัตโนมัติ + checkbox และบรรทัดสถานะอัปเดต; ถ้า default เดิมพร้อมอยู่จะไม่แตะ (กันแย่ง default)
  3. `ReassignDefaultsAwayFrom`: ปิดใช้งาน provider ที่เป็น default → ย้าย default ไป provider ที่เปิดใช้และมีโมเดลก่อน (ถ้าไม่มีเลย → ไม่มี default, เป็นแค่ warning)
  4. `UpdateDefaultStatus` + `DefaultStatusText`: โชว์เสมอว่า "ผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ: <ชื่อ> · <โมเดล>" (เขียว) หรือ "⚠ … ยังไม่ได้เลือกโมเดล (เลือกโมเดลของผู้ให้บริการที่ต้องการ ระบบจะตั้งเป็นค่าเริ่มต้นให้เอง)" (เหลือง); `AppSettings.Normalize`: ถ้าไม่มี default text → เลือก provider ที่เปิดใช้และมีโมเดลก่อน; โหมด vision ที่ไม่มี vision default → ใช้ text default
- **ทดสอบจริง (UIA):**
  - fresh → OpenRouter → fetch → ค้นหา `claude` → เลือก → checkbox default (text+Vision) ติดเอง, บรรทัดสถานะเขียว → บันทึกผ่าน (footer เหลืองเตือนเรื่อง API Key) → ใส่คีย์ → บันทึกเขียว
  - fresh → เปลี่ยน setting ที่หน้า General → บันทึกผ่าน (footer เหลืองเตือน "LM Studio ยังไม่ได้เลือกโมเดล…") — ไม่บล็อกข้าม provider อีก
  - unit tests 33/33 (เพิ่ม Normalize: เลือก provider ที่มีโมเดลเมื่อไม่มี default, vision mode ใช้ text default)
- **ภาพ:** อัปเดต `02-providers.png` (มีบรรทัดสถานะ default) และ `08-model-picker.png`
## D-017 เอนจินแปล + overlay จริงในแอป (P1 M2–M5, 2026-12-18)
- **EngineHost** (`App/Engine/EngineHost.cs`): ถือ TranslationEngine, OverlayWindow, HotkeyManager, TranslationCache; `StartEngine(target)` clone settings (JSON round-trip) + snapshot secrets → สร้าง engine; บันทึก settings ขณะรัน → restart engine + ลงทะเบียน hotkey ใหม่; จำ `General.LastTargetExe` (ตั้งค่าเริ่มต้นใน Inspector); tray: "เปิด Inspector (ควบคุมการแปล)" (bold, ดับเบิลคลิก), "ตั้งค่า MokLingo…", ออกจากโปรแกรม; หน้าตั้งค่ามีปุ่ม "เปิด Inspector" ที่ footer
- **TranslationEngine** (`App/Engine/TranslationEngine.cs`):
  - WGC thread: sample ทุก `SampleIntervalMs`; `FrameDiff` (δ20/δ45) → strong = f1hi ≥ HiFocusThreshold หรือ sHi (2 samples) ≥ HiStableFocusThreshold; activity gate = meanAbs ≥ ActivityMeanAbs หรือ f1lo ≥ 15 → OCR poll จำกัด `OcrPollMaxPerSec` + backoff `OcrBackoffSec` เมื่อ OCR hash เดิมติดกัน ≥ 3; frame size เปลี่ยน → reset + clear overlay
  - worker (STA, latest-wins, debounce `DebounceMs`; คำสั่ง manual ไม่หน่วง): Windows OCR → `OcrTextFilter.Clean` → `TextNormalizer.Sha` → hash เดิม (ไม่ใช่ manual) ข้าม → `TranslationService`: cache lookup → batch LLM (≤ TextBatchSize, system prompt + glossary เฉพาะคำที่ปรากฏใน batch + custom prompt, max_tokens, temperature, timeout) → retry missing 1 รอบ (ครึ่ง batch) → เก็บ cache; block = บรรทัดที่แปลแล้วและต่างจากต้นฉบับ; การ์ด = line + 3px bleed, glyphH = ความสูง line, bg = ColorSampler.Ring (std ≤ 24 ถึงจะใช้สีสุ่ม)
  - โหมด: **hybrid** (OCR+LLM; OCR เหลือ 0 บรรทัด + AutoVisionFallback + มี Vision provider → เรียก Vision), **ocr+llm** (ไม่ใช้ Vision), **vision** (Vision ทุก trigger); VisionOnce ใช้ได้ทุกโหมด; TranslateNow ข้าม hash gate
  - UI DispatcherTimer 100 ms: `overlay.Follow(target, show)` โดย show = ShowOverlay && (HideOverlayWhenNotForeground ? foreground == target : true); เกมปิด → หยุดเอง
- **OverlayWindow** (`App/Overlay/OverlayWindow.cs`): WPF โปร่งใส topmost + `WS_EX_TRANSPARENT|NOACTIVATE|TOOLWINDOW|LAYERED`; ตาม ext frame bounds ของเกม; วาดการ์ดด้วย `OverlayText.Fit` + `OverlayRenderParams.FromSettings(OverlaySettings)` ตาม D-011; คลิกทะลุ (พิสูจน์ด้วยการคลิกปุ่ม Settings ในเกมผ่าน overlay จริง)
- **HotkeyManager**: message-only HwndSource + RegisterHotKey 5 ปุ่มจาก settings (parse จาก HotkeyUtil), ทำงานทั้งระบบจริง; ToggleInspector → event เปิด/ซ่อน Inspector; ปุ่มที่ชนกับโปรแกรมอื่น → แจ้งใน footer ของ Inspector + log
- **InspectorWindow**: เลือกหน้าต่างเกม (auto = LastTargetExe), ▶ เริ่มแปล / ■ หยุด, แปลทันที, Vision once, ซ่อน/แสดง overlay, Auto, สถานะ + เวลา (OCR/LLM/จำนวนจุด/cache/LLM calls/provider), รายการแปล + ปุ่มคัดลอก, footer รายการ hotkeys ที่ลงทะเบียนจริง
- **Core ใหม่ (unit-tested):** `OcrTextFilter`/`TextNormalizer`, `PromptBuilder` (glossary select/hash/match), `LlmResponseParser`, `TranslationCache` (SQLite; key ตาม provider baseUrl/model/ภาษา/glossary hash/source hash), `FrameDiff`; tests รวม 61
- **ทดสอบจริงกับ Lust Island Village + LM Studio (google/gemma-4-e4b):** เปิด Inspector → เลือกเกม → เริ่มแปล: เมนูหลัก OCR 11 บรรทัด (58 ms) → LLM 2 คำขอ (10+1, 7.6 วิ) → 9 การ์ด; คลิก Settings ผ่าน overlay → ตรวจหน้าจอเปลี่ยนเอง → OCR 31→27 บรรทัด → LLM 3 คำขอ (5.8 วิ, cache 3) → 25 การ์ด; ครั้งถัดไป cache hit ไม่เรียก LLM; กดหยุดทำงานถูกต้อง
- **ข้อจำกัดที่รู้ (ไว้ทำต่อ):** OCR hash jitter บนฉากอนิเมชัน → OCR poll ~1/วิ (ประมวลผลถูกและไม่มี LLM call เพิ่มถ้า cache ครบ); ยังไม่มี ROI / paragraph grouping / vision cache; Vision grounding ของ gemma-4-e4b ยังหยาบ
- **ภาพ:** `docs/screenshots/09-inspector.png`; ภาพ overlay บนเกมเก็บในเครื่อง (gitignored): `spike/out/app_overlay_mainmenu.png`, `spike/out/app_overlay_settings.png`
## D-018 เปลี่ยนเป็นธีมสว่าง (Light) (2026-12-18, ตาม feedback ผู้ใช้)
- `App.xaml`: `ThemeMode="Dark"` → `"Light"` — คอนโทรลมาตรฐาน (TextBox/ComboBox/CheckBox/ScrollBar/Popup) เป็น Fluent Light อัตโนมัติ
- พาเลตต์ใหม่: AppBg `#F2F4F8`, PanelBg/CardBg `#FFFFFF`, CardBorder `#DCE2EC`, TextPrimary `#1B2433`, TextMuted `#5E6B7E`, Accent `#157A66` (hover `#1B8C76`; ตัวอักษรขาวบน accent contrast ≈ 4.9:1), SelectedBg `#E1F1EC`; สีสถานะถูกใช้เป็นตัวอักษรบนพื้นขาวจึงทำเข้มขึ้น: Good `#12795B`, Warn `#9A5B00`, Bad `#B3261E`
- ปุ่ม (template เอง): Secondary พื้น `#F5F7FB` (hover `#E9EEF6`), Ghost โปร่งใส (hover `#EEF2F8`), Danger พื้น `#FDEDEB` / ตัวอักษร `#9E2A22` (hover `#FBE0DD`); NavItem hover `#F1F4F9`, ProviderItem hover `#F3F6FA`; model picker panel `#F7FAFD` + list `#FFFFFF`
- `OverlayPreview` ยังวาดฉากเกมจำลองสีเข้ม (cream/red/navy/gradient) โดยตั้งใจ — เป็นตัวอย่างพื้นที่เกม ไม่ใช่ธีมแอป; `OverlayWindow`/`OverlayText` (การ์ดบนเกม) ไม่เปลี่ยน
- ทดสอบ: ไล่ทุกหน้า + model picker (OpenRouter → claude → 38 ผล) + Inspector (idle/กำลังทำงาน) + เริ่มแปลจริงบนเกม: glossary "New Game → เกมใหม่" ถูกส่งเข้า prompt (log `glossary=1`), cache key เปลี่ยนตาม glossary hash → miss แล้วเก็บใหม่ (cache=0 → รอบถัดไป cache=10, llmCalls=0)
- อัปเดตภาพหน้าจอทั้ง 9 รูปใน `docs/screenshots/` เป็นธีมสว่าง (รวม `09-inspector.png` = สถานะกำลังทำงานจริง)
## D-019 ปุ่มสีทึบใช้ตัวอักษรสีขาว — แก้บั๊ก implicit TextBlock style (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** ปุ่ม `PrimaryButton` (พื้น accent ทึบ `#157A66`: ▶ เริ่มแปล / ■ หยุด / บันทึก (Ctrl+S)) แสดงตัวอักษรสีเข้ม `#1B2433` แทนสีขาวหลังเปลี่ยนเป็นธีมสว่าง (ธีมมืดเดิม TextPrimary `#E9EDF5` ใกล้ขาวจึงดูเหมือนถูกต้อง)
- **สาเหตุ:** implicit `Style TargetType="TextBlock"` ตั้ง `Foreground=TextPrimary` → override Foreground ของข้อความที่ ContentPresenter สร้างภายใน ControlTemplate ของปุ่ม (style setter ชนะค่าที่สืบทอดจาก Button)
- **แก้:** เอา Foreground setter ออกจาก implicit TextBlock style (เหลือแค่ TextFormattingMode); ตั้ง `TextElement.Foreground="{StaticResource TextPrimary}"` ที่ root ของ SettingsWindow / InspectorWindow แทน — ข้อความทั่วไปสืบทอดสีนี้ ส่วนข้อความในปุ่มใช้ Foreground ของปุ่มเอง (Primary = `#FFFFFF`, Secondary/Ghost/Danger = เข้ม)
- **Disabled PrimaryButton:** เปลี่ยนจาก opacity 0.45 (ขาวบนเขียวจาง อ่านไม่ออก) → พื้นเทากลาง `#DDE3EA` + ตัวอักษร `#6F7B8C`
- **กฎ:** ปุ่มพื้นสีทึบ (Primary/accent) → ข้อความสีขาว; ปุ่มพื้นอ่อน (Secondary/Ghost/Danger) → ข้อความสีเข้ม
- **ยืนยัน:** ซูมภาพปุ่ม (ตัวอักษรขาวบนเขียว), รันเอนจินจริงบนเกมอีกครั้ง (glossary + cache: cache=11, LLM 0 คำขอ ✓), อัปเดตภาพหน้าจอ `docs/screenshots/01..09` ทั้งชุด
## D-020 สลับบทบาทหน้าต่าง: Inspector = หน้าหลัก, หน้าตั้งค่า = หน้ารอง (2026-12-18, ตาม feedback ผู้ใช้)
- **เดิม (ผิดเจตนา):** เปิดแอปแล้วเด้งหน้าต่างตั้งค่า (SettingsWindow) ขึ้นมาก่อน; Inspector ต้องไปกดเปิดจากปุ่มในหน้าตั้งค่าหรือ tray
- **แก้:** `App.OnStartup` เรียก `ShowInspector()` เป็นหน้าหลัก (เปิดแอป = เห็น Inspector หน้าต่างเดียว; ปิด Inspector แล้วแอปยังอยู่ใน tray) — หน้าตั้งค่าเปิดจากปุ่ม **ตั้งค่า** มุมขวาบนของ Inspector (หรือ tray → "ตั้งค่า MokLingo…")
- ปุ่ม "ตั้งค่า" ใหม่ใน header ของ Inspector (`OpenSettings_Click` → `App.ShowSettings()`); ~~ปุ่ม "เปิด Inspector" ใน footer ของหน้าตั้งค่า~~ (ถูกเอาออกแล้ว — ดู D-021); tray: "เปิด Inspector (ควบคุมการแปล)" (bold, ดับเบิลคลิก) + "ตั้งค่า MokLingo…"
- ทดสอบ: เปิดแอป → มีหน้าต่างเดียว "MokLingo Inspector" ✓; กด "ตั้งค่า" → หน้าต่างตั้งค่าเปิด (2 หน้าต่าง) ✓; อัปเดต `09-inspector.png` (มีปุ่มตั้งค่า, ธีมสว่าง)
- เอกสาร: README + docs/USAGE.md ปรับลำดับขั้นตอน (Inspector หน้าหลัก → ปุ่มตั้งค่า → ตั้งค่า AI → กลับมาเริ่มแปล)
## D-021 เอาปุ่ม "เปิด Inspector" ออกจากหน้าตั้งค่า (2026-12-18, ตาม feedback ผู้ใช้)
- ลบปุ่ม "เปิด Inspector" ใน footer ของ `SettingsWindow` + handler `OpenInspector_Click` (Inspector เป็นหน้าหลักอยู่แล้ว หน้าตั้งค่าเป็นหน้ารอง — ไม่ต้องมีปุ่มย้อนกลับ)
- ทางเปิด Inspector: เปิดแอป (หน้าหลัก), tray → "เปิด Inspector (ควบคุมการแปล)" / ดับเบิลคลิกไอคอน, หรือ `Ctrl+Alt+I`; ปุ่ม "ตั้งค่า" ใน header ของ Inspector → เปิดหน้าตั้งค่า
- อัปเดตภาพหน้าจอ `docs/screenshots/01..08` (footer ไม่มีปุ่มเปิด Inspector แล้ว) — 09-inspector ไม่เปลี่ยน
## D-022 ปรับ Inspector ให้สะอาด/มินิมอล (2026-12-18, ตาม feedback ผู้ใช้)
- **ลบ** footer ปุ่มลัดทั้งหมด (ไม่โชว์ hotkey ใน Inspector — ปุ่มลัดยังลงทะเบียนทำงานจริงเหมือนเดิม, แก้ได้ที่หน้าตั้งค่าในอนาคต); ลบข้อความ provider และ stats ที่ไม่จำเป็น
- **Header:** "MokLingo Inspector" + บรรทัดสถานะสั้น ๆ (จุดสี + "หยุดอยู่"/"กำลังทำงาน") + ปุ่ม "ตั้งค่า" — เอาข้อความยาว (ชื่อ exe/โหมด/Auto/overlay) ออก เพราะเห็นจาก checkbox/ปุ่มอยู่แล้ว
- **ปุ่ม/ป้าย:** "Vision once" → "Vision"; checkbox "แปลอัตโนมัติเมื่อข้อความเปลี่ยน" → "แปลอัตโนมัติ"; ปุ่มรีเฟรชเป็นไอคอน "↻" (ToolTip "รีเฟรชรายชื่อหน้าต่าง", AutomationProperties.Name="รีเฟรช")
- **Status:** ซ่อนเมื่อไม่มีอะไรต้องบอก (idle/หยุดปกติ = ว่าง) — แสดงเฉพาะข้อความล่าสุด/error + stats บรรทัดเดียว "OCR x ms · LLM y ms · cache z"
- **Stats = รอบแปลล่าสุด** (cache 10 = หน้านี้ใช้ cache 10 บรรทัด; ไม่ใช่ยอดสะสมที่บวมจาก OCR poll) — `TranslationEngine` เปลี่ยน `_cacheHits`/`_llmCalls`/`_llmMs` เป็นค่าของรอบล่าสุด; ข้อความ "แปลแล้ว N จุด · cache 10" (ไม่ให้มี " ·" ค้างท้าย)
- **Empty state:** ข้อความ "ยังไม่มีการแปล" กลางการ์ดรายการเมื่อยังไม่มีบล็อก
- Window ย่อเป็น 440×600; `InspectorWindow` ไม่ต้องใช้ `SettingsSession` แล้ว (ctor รับแค่ `EngineHost`)
- ทดสอบ: idle / กำลังทำงาน / หยุดแล้ว + รันบนเกมจริง (cache 10, LLM 0 ms) + อัปเดตภาพ `09-inspector.png` (สถานะกำลังทำงาน) — build 0 warning, tests 61/61
## D-023 Makefile สำหรับงาน build/run/publish (2026-12-18)
- เพิ่ม `Makefile` (GNU Make 4.x บน Windows; ใช้ `.RECIPEPREFIX = >` แทน TAB เพื่อกันเอดิเตอร์พัง; shell = `sh` ใน PATH ของเครื่องนี้)
- Targets: `help` (default) · `build` · `test` · `run` · `run-tray` (depends on build) · `publish` (single-file self-contained Release `-r $(RID) -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none` → `artifacts/publish/MokLingo.exe`) · `spike` (P0 spike project) · `clean` (dotnet clean solution+spike, ลบ artifacts/publish) · `rebuild` · `check` (build+test); options `CONFIG=Debug|Release`, `RID=win-x64|win-arm64`
- ทดสอบแล้ว: `make help`, `make build`, `make test` (61/61), `make clean`, `make spike`, `make publish` → `MokLingo.exe` 73.8 MB ไฟล์เดียว, รันด้วย `--tray` ได้ (hotkeys + tray ทำงาน), `make run-tray` ทำงาน
- README อัปเดตหัวข้อ Build เป็น Makefile (มีคำสั่ง dotnet ตรง ๆ กำกับไว้ด้วย)
## D-024 แก้บั๊ก "แปลรัว" บนหน้าจออนิเมชัน + cache ไม่ทน OCR เพี้ยน (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** อยู่หน้าเดิม (เมนูหลักมีคลื่นอนิเมชัน) แต่เรียก LLM ซ้ำเรื่อย ๆ ทีละ 1–2 บรรทัด; สลับเมนู ↔ หน้าตั้งค่าแล้วแปลใหม่ทุกครั้ง
- **สาเหตุ (จาก log + cache.db จริง):** Windows OCR บนพื้นหลังอนิเมชันอ่านข้อความเพี้ยนไม่ซ้ำกันทุกครั้ง — "Horny Waifus" กลายเป็น 15+ แบบ (`Horoy Waifus>`, `Horny Waifu*.`, `Horny"Waifus,`, `Herpy waifusa.` …); cache key เดิมเป็น hash ของข้อความดิบ → ทุก variant เป็น key ใหม่ → LLM ถูกเรียกต่อ variant; และพบว่า target default ตอนเกมไม่เปิดไปเลือก explorer.exe (Program Manager / File Explorer) → แปลหน้าต่าง explorer ด้วย
- **แก้ (Core):**
  - `TextNormalizer.CacheKey`: เก็บเฉพาะตัวอักษร/ตัวเลข (lowercase) ตัดช่องว่าง/เครื่องหมาย → `Horoy; Waifus>.` == `horoy waifus` == `Horoy Waifus`; `TranslationCache.SourceHash` ใช้ CacheKey → screen hash + cache key ทนต่อ jitter เครื่องหมาย/ตัวพิมพ์/ช่องว่าง
  - `TextNormalizer.IsFuzzyMatch` / `Similarity` (normalized Levenshtein ≥ 0.84, key ≥ 6 ตัว, ผลต่างความยาว ≤ max(2, 20%)) → `horoywaifus` จับ `hornywaifus`, `closeiesc` จับ `closeesc`
  - `TranslationCache.GetScope` + `TranslationService.TranslateRoundAsync`: exact key → fuzzy reuse จาก cache (in-memory ต่อ scope) → ถ้ายังไม่เจอต้อง "ยืนยัน" (key ต้องอยู่ใน confirmedKeys = รอบ OCR ก่อนหน้า) จึงส่ง LLM; ข้อความ flicker จึงไม่ถึง LLM; คืน UnconfirmedKeys ให้ engine
- **แก้ (Engine):** `TranslationEngine` เก็บ `_prevKeys`/`_pendingConfirm`/`_confirmRequest`; screen hash จาก CacheKey; มี unconfirmed → ขอ confirm poll ทันที (WGC thread เห็น `_confirmRequest` แล้วโพสต์ snapshot; worker ผ่าน hash-gate เพราะ `_pendingConfirm.Count > 0`) → รอบถัดไปยืนยันแล้วค่อยเรียก LLM; manual "แปลทันที" ข้าม gate; log `[translate] … exact= fuzzy= llmCalls= unconfirmed=`
- **แก้ (Inspector/WindowFinder):** ตัด explorer.exe และ shell windows (SearchHost, StartMenuExperienceHost, ShellExperienceHost, TextInputHost, LockApp, SystemSettings) ออกจากรายการ target; Inspector ไม่ auto-pick หน้าต่างแรก — เลือกเฉพาะ `LastTargetExe` ที่ตรง (ไม่งั้น placeholder "เลือกหน้าต่างเกม…")
- **ทดสอบจริง (Lust Island Village, LM Studio gemma-4-e4b, ~70 วิ):**
  - เมนูหลัก 16 วิ (คลื่นอนิเมชัน): OCR ~20 รอบ ทุกรอบ llmCalls=0 (exact+fuzzy); variant เดี่ยวถูกกันเป็น unconfirmed (ไม่เรียก LLM)
  - คลิก Settings ครั้งแรก: 27 บรรทัด → fuzzy 25 (จาก cache เดิม), unconfirmed 2 → confirm poll → LLM 1 คำขอ (2 items, 2.66 วิ) → 25 การ์ด
  - กลับเมนู 14 วิ: llmCalls=0 ทุกรอบ; เข้า Settings อีกครั้ง: exact=2 fuzzy=25 llmCalls=0
  - รวมทั้ง session: LLM เรียก 1 ครั้ง (2 items) เทียบ log เดิมที่เรียกซ้ำหลายสิบครั้ง
- unit tests 79/79 (เพิ่ม CacheKey / IsFuzzyMatch / Similarity / SourceHash normalized / GetScope)
## D-025 แก้บั๊กจากการรีวิวทั้งแอป (2026-12-18)
- **EngineHost restart:** ตรวจ config (`ValidateStartup`) ก่อนหยุดเอนจินเดิม; ถ้า restart ล้มเหลว/สร้างเอนจินไม่ได้ขณะมีเอนจินรันอยู่ จะ publish สถานะ stopped + error (`PublishStopped(..., isError:true)`) — ไม่ค้าง Running true ทั้งที่ `_engine == null`; เพิ่ม `ClearCache()` ที่ล้าง cache และรีสตาร์ทเอนจินถ้ารันอยู่
- **Vision:** `RunVision` เก็บ thumbnail ล่าสุด + เวลาเรียก; auto/fallback ข้ามเมื่อ FocusMax < min(HiFocus, 40) หรือเร็วกว่า `OcrBackoffSec`; manual (Translate now / Vision once) ข้าม guard ได้; หลัง Vision สำเร็จล้าง `_confirmRequest`
- **Confirm poll / OCR jitter:** confirm poll ใช้ `_nextPollAllowedMs` + `pollMs` เดียวกับ OCR poll (ไม่ bypass backoff); `FrameDiff.UpdateStable` ใช้ `_s.Engine.StableSamples` แทน 2; `BlocksEquivalent` (tolerance 8 px) ทำให้ OCR jitter บนจออนิเมชันไม่ repaint/reset streak; `_unchangedStreak` นับเมื่อผลลัพธ์เหมือนเดิม
- **Fuzzy/Cache:** `IsFuzzyMatch` ปฏิเสธ trailing extension 1-2 ตัวอักษร (`newgame`/`newgames`, `setting`/`settings`, `potion`/`potions`); `CacheKey` ใช้ `Rune` + UnicodeCategory เก็บ combining marks (ไม่ยุบ decomposed kana/สระ); fuzzy same-key hit (แถวเก่าที่ hash แบบเก่า) ถูก rekey ผ่าน `PutMany`; `GetScope` เรียง `created_at DESC`; Custom Prompt ที่ไม่ว่างถูกใส่ hash ใน cache scope (prompt ว่างคง key เดิม); ปุ่ม "ล้าง cache คำแปล" ในหน้า About
- **Hotkeys:** `HotkeyUtil` รับเฉพาะ ASCII A-Z/0-9 ให้ตรงกับ `HotkeyManager.TryParse`; `HotkeyManager.LastError` + `SettingsSession.HotkeyWarning` แสดงคำเตือนในหน้า ปุ่มลัด (รวม invalid/ชนโปรแกรมอื่น)
- **Settings/UI:** `SettingsStore.Load` สำรองไฟล์เสียเป็น `settings.json.corrupt`; `SettingsWindow.UpdateSaveState` reset ข้อความ "ยังไม่บันทึก" หลัง Discard; ช่องสี Overlay เก็บค่าที่พิมพ์ (แม้ผิด) เพื่อให้ Validate แจ้ง error ไม่เงียบ; ลบ checkbox `StartWithWindows`/`StartMinimizedToTray` ที่ไม่ทำงาน (เหลือ `--tray` เท่านั้น)
- **Glossary CSV:** parser รองรับ quoted comma/quote/newline หลายบรรทัด + BOM; import อัปเดตของเดิมตาม GameKey+Source
- **Lean/Docs:** ลบ `RegisteredCombos`/`RegisteredHotkeys`/`LastHotkeyWarning`/`TranslationCache.Prune`/Native ที่ไม่ใช้; อัปเดต About/README; unit tests 86/86 (เพิ่ม fuzzy plural, combining mark, hotkey `Ctrl+ก`, corrupt backup); build 0 warning; smoke launch + เปิด Settings ผ่าน UIA ผ่าน
## D-026 เกมขยับตลอดแต่ต้องไม่แปลรัว + Inspector ไม่ปักหมุดบนสุด (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** เกมมีอนิเมชัน/ข้อความขยับตลอด; OCR แต่ละรอบได้จำนวน/ตัวอักษรเพี้ยน ทำให้ยังมี translate round และวาดการ์ดใหม่บ่อย; Inspector ตั้ง `Topmost=True` จึงลอยทับเกมตลอด
- **แก้ (TranslationEngine):**
  - `sameVisibleBlocks`: ถ้าชุดการ์ดใหม่เป็นการ์ดคำแปลเดิม (subset ของที่แสดงอยู่) และจำนวนต่างกันไม่เกิน max(2, 35%) ถือเป็น OCR jitter — ไม่วาด overlay ใหม่ ไม่ reset `_unchangedStreak`
  - whole-screen stability gate: `MatchKeys` จับคู่บรรทัดแบบ exact/fuzzy กับ pass ก่อนหน้า; บรรทัดใหม่จะส่ง LLM ต่อเมื่อทุกบรรทัดในรอบปัจจุบัน match กับรอบก่อน (ไม่มีบรรทัดใหม่เทียบรอบก่อน) และผ่าน cooldown
  - LLM cooldown: อย่างน้อย `2 × OcrBackoffSec` (ค่าเริ่มต้น 3.0 วิ) ระหว่างรอบที่เรียก LLM/Vision จริง; cache/fuzzy hits ยังแสดงทันที; ปุ่ม "แปลทันที"/"Vision once" (`force != 0`) ข้าม gate/cooldown
  - strong trigger ใช้ rate limit เดียวกับ activity poll (`_nextPollAllowedMs`) ไม่ให้อนิเมชันเรียก OCR ทุกเฟรม และไม่ reset `_unchangedStreak` ที่ WGC thread
  - Vision guard ใช้ thumbnail + FocusMax ≥ min(HiFocus, 40) + `OcrBackoffSec` + LLM cooldown ร่วมกับข้อความ
- **แก้ (Inspector):** `Topmost="False"` — ไม่ปักหมุดบนสุด ต้อง Alt-Tab/คลิกกลับถึงจะขึ้นหน้าเกม
- **ทดสอบ E2E เมนูเกม (1280×720, LM Studio, 16 วิ):** หลังรอบแรกผ่าน OCR jitter ทุก pass ถูก skip (`unchanged screen (OCR jitter)`), `llmCalls=0`; build 0 warning, tests 86/86; smoke ยืนยัน UIA `IsTopmost=False`
## D-027 หยุด overlay เด้งรัวๆ จาก OCR variant ที่ได้คำแปลคนละแบบ (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** หลังแก้แปลรัวแล้ว ผู้ใช้เห็นการ์ด text overlay เด้ง/เปลี่ยนข้อความรัวๆ บนเมนูเกมที่มีอนิเมชัน
- **สาเหตุ:** cache เก่ามีหลาย variant ของข้อความเดียวกันแต่คำแปลไทยคนละแบบ; OCR แต่ละรอบอ่าน variant ต่างกัน → exact cache hit ได้คำแปลต่างกัน → `sameVisibleBlocks` (เทียบค่า translation ตรงๆ) ไม่จับเป็น jitter → `ShowBlocks` วาดการ์ดใหม่ทุก pass
- **แก้ (TranslationEngine):** เพิ่ม candidate stability gate — ถ้าการ์ดชุดใหม่ต่างจากที่แสดงอยู่น้อย (`changeRatio < 35%` และจำนวนต่างไม่เกิน max(2, 35%)) และรอบนั้นไม่มี LLM call ใหม่ จะยังไม่สลับการ์ด; เก็บ `_candidateBlocks` + `_candidateSinceMs` ต้องได้ชุดการ์ดเดิมต่อเนื่องอย่างน้อย `2 × OcrBackoffSec` (default 3 วิ, clamp 1.5–6 วิ) จึงสลับ; ถ้าเป็น big change หรือมี `LlmCalls > 0` (ข้อความใหม่แปลเสร็จ) สลับทันที; manual `force != 0` ข้าม gate; `sameVisibleBlocks`/candidate wait ไม่เรียก `PushOverlay`/`RaiseBlocks`
- **ทดสอบ E2E เมนูเกม (16 วิ):** หลังรอบแรก `jitter=6`, `candidate=3`, `llm=0`; การ์ดที่แสดงไม่ถูกวาดใหม่ระหว่าง jitter/candidate; build 0 warning, tests 86/86
## D-028 ปรับความไว (responsive) โดยยังกันแปลรัว/การ์ดเด้ง (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** หลังเพิ่ม gate กัน jitter หลายชั้น แอปช้าลงไม่ทันใจเมื่อเทียบกับแอปแปลทั่วไป (รอ stable หลายรอบ + cooldown 3 วิ + poll backoff)
- **แก้:**
  - Cache scope เป็น **v2** (`TranslationService`: `"v2|" + glossaryHash + prompt`) — ไม่ใช้แถว cache เก่าที่มี variant คำแปลไทยไม่ตรงกัน (ต้นเหตุการ์ดเด้ง); สร้างแถว canonical ใหม่หนึ่งรายการต่อข้อความ (ครั้งแรกของแต่ละหน้าจะเรียก LLM หนึ่งครั้ง แล้ว cache ใช้ได้เร็ว)
  - `majorScreenChange`: เปลี่ยนหน้าจอชัดเจน (มีบรรทัดใหม่ ≥2 และ ≥50% ของจอ) ส่ง LLM ได้ทันทีโดยไม่ต้องรอ whole-screen confirm; เปลี่ยนเล็กน้อย (บทสนทนา 1 บรรทัด/HUD) ยังต้อง match รอบก่อน + confirm
  - Confirm poll มีเลนเร็วของตัวเอง (`_nextConfirmAllowedMs` 250 ms) ไม่รอ poll backoff; strong change มีเลนเร็ว 300 ms (`_nextStrongAllowedMs`) และรีเซ็ต `_nextPollAllowedMs` เป็น ≤500 ms
  - LLM cooldown ลดจาก 3.0 วิ → 0.75 วิ (`0.5 × OcrBackoffSec`, clamp 0.5–2 วิ)
  - Candidate stability ของการ์ดเปลี่ยนเล็กน้อย: ต้องได้ชุดเดิม 2 รอบติด + อายุ ≥300 ms (จากเดิม 3 วิ) — ยังกัน variant เด้งบนเมนู แต่เปลี่ยนหน้า cache จริงเร็วขึ้น
- **ทดสอบ E2E เมนูเกม (1280×720, LM Studio):** ครั้งแรก LLM 1 คำขอ (10 items, 3.9 วิ) → ได้ 8 การ์ด; หลังจากนั้นทุก pass เป็น `unchanged screen (OCR jitter)` ไม่มี LLM/repaint เพิ่ม; build 0 warning, tests 86/86
## D-029 เอา duplicate ปุ่มซ่อน/แสดง overlay ออกจาก Inspector (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** Inspector มีทั้งปุ่ม "ซ่อน overlay"/"แสดง overlay" และ checkbox "แสดง overlay" ทำหน้าที่เดียวกันซ้ำซ้อน
- **แก้:** ลบปุ่ม `OverlayButton` + handler `Overlay_Click` + การอัปเดตใน `ApplyStatus`; เหลือ checkbox **แสดง overlay** เป็นตัวควบคุมเดียว (hotkey `Ctrl+Alt+H` ยังใช้ได้เหมือนเดิม); อัปเดต USAGE
## D-030 เปลี่ยนฉากแล้วคำแปลเก่าต้องหายทันที (2026-12-18, ตาม feedback ผู้ใช้)
- **อาการ:** เปลี่ยนฉาก/หน้าใหม่แล้วการ์ดคำแปลของฉากเดิมยังค้างบนจอระหว่างรอ cache/LLM (หรือรอ Vision) ทำให้อ่านสับสน
- **แก้ (`TranslationEngine`):**
  - เมื่อ `majorScreenChange` (บรรทัดใหม่ ≥2 และ ≥50% ของจอ) → เรียก `ClearBlocks()` ก่อน `TranslateRoundAsync` — overlay เก่าหายทันที; การ์ดชุดใหม่ (cache หรือหลัง LLM) จะถูกวาดเมื่อพร้อม
  - OCR ได้ 0 บรรทัด + auto Vision fallback → `ClearBlocks()` ก่อนเรียก Vision
  - `RunVision` ก่อนยิงคำขอจริง → `ClearBlocks()` (กันการ์ดฉากเก่าค้างระหว่าง Vision ใช้เวลา 5–10 วิ)
  - การเปลี่ยนเล็กน้อย (jitter/candidate/dialogue บรรทัดเดียว) ยังคงการ์ดเดิมไว้ตาม D-027/D-028 เพื่อไม่ให้กระพริบ; ปุ่ม "แปลทันที" ยังทำงานเหมือนเดิม
- **ทดสอบ:** build (Release) 0 warning, tests 86/86; ยังไม่ได้ E2E คลิกเปลี่ยนฉากจริง (แอปผู้ใช้เปิดค้างอยู่ตอน build)
