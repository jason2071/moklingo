# MokLingo

> หมอกคำแปลลอยทับหน้าจอเกม — generic screen-overlay translator สำหรับ Windows

จับภาพหน้าต่างเกม → อ่านข้อความ (OCR local) → แปลด้วย LLM → วาดคำแปลไทยทับตำแหน่งข้อความเดิม
โดยผู้เล่นยังคลิก/เล่นเกมได้ตามปกติ (overlay click-through, always-on-top, transparent) และไม่แตะไฟล์เกม

## Stack

- C# WPF บน .NET 10 (LTS), Windows x64 เท่านั้น
- Windows Graphics Capture (WGC) + Direct3D11 สำหรับจับภาพหน้าต่างเกม
- OCR local (`Windows.Media.Ocr` หรือ RapidOCR) → LLM แปลข้อความ (LM Studio / OpenRouter / OpenAI-compatible / Anthropic / Gemini)
- Vision LLM เป็น fallback, SQLite cache, glossary ต่อเกม

## สถานะ

- [x] ตกลง spec + แผนงาน (P0 / P1 / P2)
- [x] **P0 — Spike** (WGC capture, overlay click-through, change detection, OCR+LLM end-to-end) — **GO** ดู `spike/RESULTS.md`
- [ ] P1 — MVP
- [ ] P2 — ต่อยอด

## Providers เริ่มต้น

- **LM Studio** — `http://localhost:1235/v1` (OpenAI-compatible; ทดสอบกับ `google/gemma-4-e4b`)
- **OpenRouter** — `https://openrouter.ai/api/v1` (ใส่คีย์ในหน้าตั้งค่า)
- Ollama / OpenAI-compatible อื่น ๆ ใช้ `baseUrl` เดียวกัน

## โครงสร้าง

```
src/MokLingo.App     WPF app (tray, settings, overlay, inspector)
src/MokLingo.Core    pipeline / cache / providers (ไม่ผูก Win32, unit-test ได้)
tests/MokLingo.Core.Tests
spike/               P0 experiments (ไม่ ship)
```

## Build

```powershell
dotnet build MokLingo.slnx
dotnet test MokLingo.slnx
```

## เอกสาร

- ผลการทดลอง P0: `spike/RESULTS.md`
- บันทึกการตัดสินใจ: `docs/DECISIONS.md`
