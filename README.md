# MokLingo

> หมอกคำแปลลอยทับหน้าจอเกม — generic screen-overlay translator สำหรับ Windows

จับภาพหน้าต่างเกม → อ่านข้อความ (OCR local) → แปลด้วย LLM → วาดคำแปลไทยทับตำแหน่งข้อความเดิม
โดยผู้เล่นยังคลิก/เล่นเกมได้ตามปกติ (overlay click-through, always-on-top, transparent) และไม่แตะไฟล์เกม

## Stack

- C# WPF บน .NET 10 (LTS), Windows x64 เท่านั้น
- Windows Graphics Capture (WGC) + Direct3D11 สำหรับจับภาพหน้าต่างเกม
- OCR local (`Windows.Media.Ocr`) → LLM แปลข้อความ (LM Studio / OpenRouter / Ollama / OpenAI-compatible)
- Vision LLM เป็น fallback/manual, SQLite cache, glossary ต่อเกม

## สถานะ

- [x] ตกลง spec + แผนงาน (P0 / P1 / P2)
- [x] **P0 — Spike** (WGC capture, overlay click-through, change detection, OCR+LLM end-to-end) — **GO** ดู `spike/RESULTS.md`
- [ ] P1 — MVP
  - [x] **M1 หน้าตั้งค่าและจัดการ** — 7 หน้า, DPAPI secrets, ทดสอบผู้ให้บริการ, glossary/CSV, preview overlay สด, tray, single-instance
  - [x] **M2 Capture & Overlay** — WGC + change detection (activity gate / fast path / persistent focus) + overlay จริงแบบ click-through
  - [x] **M3 OCR** — Windows OCR (en-US) + ตัวกรองบรรทัดขยะ (non-ASCII / ตัวเลข / เวอร์ชัน)
  - [x] **M4 Translation & Cache** — batch LLM (≤ batch), glossary injection, retry id ที่ขาด, SQLite cache, Vision fallback/once
  - [x] **M5 Render & Control** — OverlayText same-size, Inspector (เริ่ม/หยุด/แปลทันที/Vision/Auto/overlay + รายการแปล+คัดลอก), ปุ่มลัดจริง (RegisterHotKey)
  - [ ] M6 Ship & polish — ROI/paragraph grouping, Vision tuning, single-file publish
- [ ] P2 — ต่อยอด

## เริ่มใช้งาน (แปลเกมจริงในแอป)

> **Inspector = หน้าหลัก** (เปิดขึ้นมาเองตอนเริ่มแอป) · **หน้าตั้งค่า = หน้ารอง** (เปิดจากปุ่ม **ตั้งค่า** มุมขวาบนของ Inspector หรือ tray → "ตั้งค่า MokLingo…")

1. **เปิดแอป** — หน้าหลักคือ **Inspector** (หน้าควบคุมการแปล)

```powershell
dotnet run --project src/MokLingo.App
```

2. **ตั้งค่า AI (ครั้งแรก)** — กดปุ่ม **ตั้งค่า** มุมขวาบนของ Inspector → หน้าต่างตั้งค่าเปิดขึ้น → ที่หน้า **ผู้ให้บริการ AI**: เลือก LM Studio (กด "ทดสอบ & ดึงรายการโมเดล" → เลือกโมเดลอัตโนมัติ) หรือ OpenRouter (วาง API Key → ค้นหา/เลือกโมเดล) → กด **บันทึก (Ctrl+S)** → ปิดหน้าต่างตั้งค่าได้เลย (ซ่อนลง tray)

3. **เปิดเกมแบบ Windowed / Borderless** (ไม่ใช่ Fullscreen exclusive)

4. **กลับมาที่ Inspector:** เลือก **หน้าต่างเกม** (ค่าเริ่มต้นจำเกมล่าสุดให้) → กด **▶ เริ่มแปล**

5. **สลับไปที่หน้าต่างเกม** → overlay จะแสดงก็ต่อเมื่อเกมอยู่หน้าจอ (ตั้งได้ที่หน้า ทั่วไป) → เมื่อข้อความเปลี่ยน ระบบแปลและวาดคำแปลไทยทับให้เอง

| ใน Inspector | ทำอะไร |
|---|---|
| ▶ เริ่มแปล / ■ หยุด | เริ่ม/หยุดเอนจิน (capture → OCR → แปล → overlay) |
| แปลทันที (`Ctrl+Alt+R`) | บังคับอ่าน+แปลเฟรมปัจจุบันทันที (ข้าม text-hash gate; ยังใช้ cache) |
| Vision once (`Ctrl+Alt+V`) | ส่งภาพนี้ให้ Vision LLM อ่าน+แปลทั้งภาพ |
| แปลอัตโนมัติ (`Ctrl+Alt+T`) | เปิด/ปิดการแปลเมื่อข้อความเปลี่ยน |
| ซ่อน/แสดง overlay (`Ctrl+Alt+H`) | ซ่อน/แสดงการ์ดคำแปล (panic) |
| รายการแปล + คัดลอก | ดูข้อความต้นฉบับ → คำแปลล่าสุด และคัดลอกได้ |

- โหมดการแปล (หน้า **การแปล & Engine**): **Hybrid** (OCR → LLM, Vision ช่วยเมื่อ OCR ไม่พบข้อความ) · **OCR + LLM เท่านั้น** · **Vision LLM เท่านั้น**
- Cache: `%LOCALAPPDATA%\MokLingo\cache.db` — key ตาม provider/model/ภาษา/glossary hash/ข้อความต้นฉบับ (แก้ glossary หรือเปลี่ยนโมเดล = แปลใหม่เอง)
- แก้การตั้งค่าแล้วกดบันทึกขณะเอนจินทำงาน → เอนจินรีสตาร์ทด้วยค่าใหม่ให้เอง (รวมถึงลงทะเบียนปุ่มลัดใหม่)
- ภาพหน้าจอ: Inspector → `docs/screenshots/09-inspector.png` · ภาพ overlay บนเกมเก็บในเครื่องที่ `spike/out/app_overlay_*.png` (ไม่ commit ภาพเกมขึ้น repo)

## Providers เริ่มต้น

- **LM Studio** — `http://localhost:1235/v1` (OpenAI-compatible; ทดสอบกับ `google/gemma-4-e4b`)
- **OpenRouter** — `https://openrouter.ai/api/v1` (ใส่คีย์ในหน้าตั้งค่า)
- **Ollama** — `http://localhost:11434/v1`
- OpenAI-compatible อื่น ๆ (OpenAI, DeepSeek ฯลฯ) เพิ่มเองในหน้าผู้ให้บริการ AI ด้วย `baseUrl` เดียวกัน

## โครงสร้าง

```
src/MokLingo.App     WPF app: App/SettingsWindow/InspectorWindow, Pages/ (7 หน้า), Controls/OverlayPreview,
                     Rendering/ (OverlayText, ImageEncoder, ColorSampler), Overlay/OverlayWindow,
                     Capture/ (WgcCapture), Ocr/WindowsOcrEngine, Translation/ (LlmClient, TranslationService),
                     Engine/ (TranslationEngine, EngineHost, HotkeyManager), Services/ (SettingsSession, SecretStore, ProviderTester, Tray, Log)
src/MokLingo.Core    AppPaths, Settings/ (AppSettings, SettingsStore, HotkeyUtil, ModelCatalog),
                     Text/ (OcrTextFilter, TextNormalizer), Translation/ (PromptBuilder, LlmResponseParser, TranslationCache),
                     Capture/FrameDiff — ไม่ผูก Win32, unit-test ได้
tests/MokLingo.Core.Tests   61 unit tests (settings, model catalog, OCR filter, prompt/glossary, parser, cache, frame diff, hotkeys)
spike/               P0 experiments + RESULTS.md (ไม่ ship)
docs/                DECISIONS.md, USAGE.md, screenshots/
```

## Build (Makefile)

```powershell
make            # help — list targets
make build      # build solution (Debug)
make test       # unit tests (61)
make run        # run the app (Inspector = main window)
make run-tray   # run hidden in the system tray
make publish    # single-file self-contained exe -> artifacts/publish/MokLingo.exe (~74 MB)
make spike      # build the P0 spike CLI
make clean      # clean bin/obj + artifacts/publish
make check      # build + test
```

- Options: `CONFIG=Debug|Release` (เช่น `make build CONFIG=Release`), `RID=win-x64|win-arm64`
- Recipes ใช้ `>` เป็น recipe prefix (`.RECIPEPREFIX`, GNU Make ≥ 3.82) — ไม่ต้องใช้ TAB; บน Windows ใช้ GNU Make (scoop/winget) คู่กับ `sh` ใน PATH

หรือใช้ `dotnet` ตรง ๆ:

```powershell
dotnet build MokLingo.slnx
dotnet test MokLingo.slnx
```

## เอกสาร

- วิธีใช้งาน: `docs/USAGE.md`
- ผลการทดลอง P0: `spike/RESULTS.md`
- บันทึกการตัดสินใจ: `docs/DECISIONS.md`
