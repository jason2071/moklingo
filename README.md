# MokLingo

> หมอกคำแปลลอยทับหน้าจอเกม — generic screen-overlay translator สำหรับ Windows

จับภาพหน้าต่างเกม → อ่านข้อความ (OCR local) → แปลด้วย LLM → วาดคำแปลไทยทับตำแหน่งข้อความเดิม
โดยผู้เล่นยังคลิก/เล่นเกมได้ตามปกติ (overlay click-through, always-on-top, transparent) และไม่แตะไฟล์เกม

## Stack

- C# WPF บน .NET 10 (LTS), Windows x64 เท่านั้น
- Windows Graphics Capture (WGC) + Direct3D11 สำหรับจับภาพหน้าต่างเกม
- OCR local (`Windows.Media.Ocr` หรือ RapidOCR) → LLM แปลข้อความ (LM Studio / OpenRouter / OpenAI-compatible / Anthropic / Gemini)
- Vision LLM เป็น fallback, SQLite cache (M4), glossary ต่อเกม

## สถานะ

- [x] ตกลง spec + แผนงาน (P0 / P1 / P2)
- [x] **P0 — Spike** (WGC capture, overlay click-through, change detection, OCR+LLM end-to-end) — **GO** ดู `spike/RESULTS.md`
- [ ] P1 — MVP
  - [x] **P1 M1 + หน้าตั้งค่าและจัดการ** — หน้าต่าง Settings 7 หน้า, บันทึก `settings.json` + DPAPI secrets, ทดสอบผู้ให้บริการ, glossary, preview overlay สด, tray, single-instance (v0.2.0)
  - [ ] M2 Capture & Overlay · M3 OCR & Grouping · M4 Translation & Cache · M5 Render & Control · M6 Ship
- [ ] P2 — ต่อยอด

## เริ่มใช้งาน (หน้าตั้งค่าและจัดการ)

```powershell
dotnet run --project src/MokLingo.App          # เปิดหน้าตั้งค่า + tray icon
dotnet run --project src/MokLingo.App -- --tray # เริ่มแบบซ่อนใน System Tray
```

หน้าตั้งค่ามี 7 หน้า (เมนูซ้าย):

| หน้า | ปรับอะไรได้ |
|---|---|
| **ทั่วไป** | ภาษาต้นทาง/เป้าหมาย, เริ่มซ่อนลง tray, แสดง overlay เฉพาะเมื่อเกมอยู่ด้านหน้า |
| **ผู้ให้บริการ AI** | LM Studio / OpenRouter / Ollama / เพิ่มผู้ให้บริการเอง (OpenAI-compatible): Base URL, API Key (เข้ารหัส DPAPI), ปุ่ม "ทดสอบ & ดึงรายการโมเดล" (เรียก `/models` จริง), **ตัวเลือกรายการโมเดลแบบค้นหาได้ — เรียงตามชื่อ (ชื่อ provider มาก่อน), แสดง context length, กรองเฉพาะโมเดลที่ให้ข้อความออก, ค้นหาได้หลายคำ เช่น `gemini flash`** (OpenRouter ~472 โมเดลเปิดรายการให้อัตโนมัติ; LM Studio มีโมเดลเดียวเลือกให้เลย), ตั้งค่าเริ่มต้น, เปิด/ปิด, ลบ |
| **การแปล & Engine** | โหมด (Hybrid / OCR+LLM / Vision), สวิตช์ Vision อัตโนมัติ + คำเตือนความเป็นส่วนตัว, batch, max tokens, temperature, timeout, custom prompt, ค่าการตรวจจับข้อความ (sample/debounce/stable/HiFocus/HiStable/activity/poll/backoff) |
| **Overlay** | ฟอนต์, ขนาดเทียบต้นฉบับ (%), ย่อได้ต่ำสุด, ขนาดต่ำสุด/สูงสุด, ความทึบการ์ด, padding, มุมโค้ง, สุ่มสีพื้นหลัง/ปิด, สีการ์ดสำรอง, สีตัวอักษรอัตโนมัติ/กำหนดเอง — **พร้อม preview สด** ที่วาดด้วยกฎเดียวกับ overlay จริง |
| **คำศัพท์เฉพาะ (Glossary)** | เพิ่ม/แก้/ลบ/เปิด-ปิด รายการต่อเกม (`*` = ทุกเกม หรือชื่อ exe), กรองตามเกม, นำเข้า/ส่งออก CSV (UTF-8 BOM) |
| **ปุ่มลัด** | 5 ปุ่มลัด (toggle auto, แปลทันที, Vision once, Inspector, ซ่อน overlay) + ตรวจรูปแบบ/ปุ่มซ้ำตอนบันทึก |
| **ข้อมูล & เกี่ยวกับ** | ตำแหน่งโฟลเดอร์ข้อมูล + เปิดโฟลเดอร์, จำนวนคีย์ที่บันทึก, ลบคีย์ทั้งหมด, คืนค่าเริ่มต้นทั้งหมด, เวอร์ชัน |

- บันทึกด้วยปุ่ม **บันทึก (Ctrl+S)** หรือ Enter ในช่องตัวเลข; ปิดหน้าต่าง = ซ่อนลง tray (ออกจริงจากเมนู tray)
- **ค่าเริ่มต้นอัตโนมัติ:** เลือก/พิมพ์โมเดลให้ผู้ให้บริการไหน ระบบจะตั้งผู้ให้บริการนั้นเป็นค่าเริ่มต้น (ข้อความ + Vision) ให้เองถ้าค่าเริ่มต้นเดิมยังไม่พร้อม (ยังไม่มีโมเดล/ถูกปิด) — ไม่ต้องไปตั้งค่าผู้ให้บริการอื่นก่อน; บรรทัดสถานะใต้ช่องตัวเลือกจะบอกเสมอว่า "ผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ: …" คือใครและพร้อมหรือยัง; ปิดใช้งานผู้ให้บริการที่เป็นค่าเริ่มต้น → ระบบย้ายค่าเริ่มต้นให้ตัวอื่นที่เปิดใช้อยู่
- **Validation:** บันทึกจะถูกบล็อกเฉพาะข้อมูลที่พิมพ์ผิดเอง (Base URL ของผู้ให้บริการที่เปิดใช้, ปุ่มลัดผิดรูปแบบ/ซ้ำ, สี hex) — ส่วน "ยังไม่พร้อมแปล" (ผู้ให้บริการเริ่มต้นยังไม่มีโมเดล / ยังไม่ได้ใส่ API Key ของผู้ให้บริการระยะไกล / โหมด Vision ยังไม่มี Vision default) **บันทึกผ่านพร้อมข้อความเตือนสีเหลือง** ที่ footer (ชี้เพื่อดูรายการเต็ม) ไม่บล็อกการบันทึก
- ข้อมูลเก็บที่ `%LOCALAPPDATA%\MokLingo\`: `settings.json` (การตั้งค่า ไม่มีความลับ) · `secrets.dat` (API key เข้ารหัส DPAPI CurrentUser) · `logs\app-yyyyMMdd.log`
- หมายเหตุ: หน้า Engine/Hotkeys บันทึกค่าไว้แล้ว แต่การลงทะเบียน hotkey จริงและการใช้ค่าเหล่านี้จะเริ่มทำงานเมื่อต่อเอนจิน (M2–M5)

### ภาพหน้าจอ

| Overlay (preview สด) | ผู้ให้บริการ AI |
|---|---|
| ![Overlay](docs/screenshots/04-overlay.png) | ![Providers](docs/screenshots/02-providers.png) |

| ตัวเลือกโมเดล (ค้นหา + เรียงตามชื่อ) |
|---|
| ![Model picker](docs/screenshots/08-model-picker.png) |

ดูครบทุกหน้าได้ที่ `docs/screenshots/` (01-general, 02-providers, 03-engine, 04-overlay, 05-glossary, 06-hotkeys, 07-about, 08-model-picker)

## Providers เริ่มต้น

- **LM Studio** — `http://localhost:1235/v1` (OpenAI-compatible; ทดสอบกับ `google/gemma-4-e4b`)
- **OpenRouter** — `https://openrouter.ai/api/v1` (ใส่คีย์ในหน้าตั้งค่า)
- **Ollama** — `http://localhost:11434/v1`
- Ollama / OpenAI-compatible อื่น ๆ (OpenAI, DeepSeek ฯลฯ) เพิ่มเองในหน้าผู้ให้บริการ AI ด้วย `baseUrl` เดียวกัน

## โครงสร้าง

```
src/MokLingo.App     WPF app: App/SettingsWindow, Pages/ (7 หน้า), Controls/OverlayPreview,
                     Rendering/OverlayText (same-size fit), Services/ (SettingsSession, SecretStore DPAPI, ProviderTester, Tray, Log)
src/MokLingo.Core    AppPaths, Settings/ (AppSettings models, SettingsStore JSON, HotkeyUtil) — ไม่ผูก Win32, unit-test ได้
tests/MokLingo.Core.Tests   unit tests สำหรับ settings/normalize/round-trip/hotkeys
spike/               P0 experiments (ไม่ ship) + RESULTS.md
docs/                DECISIONS.md, screenshots/
```

## Build

```powershell
dotnet build MokLingo.slnx
dotnet test MokLingo.slnx
```

## เอกสาร

- วิธีใช้งาน (ตั้งค่า + ทดลองแปลเกมผ่านสไปก์): `docs/USAGE.md`
- ผลการทดลอง P0: `spike/RESULTS.md`
- บันทึกการตัดสินใจ: `docs/DECISIONS.md`
