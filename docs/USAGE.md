# วิธีใช้ MokLingo

ตั้งค่า AI ในแอป → บันทึก → (ตอนนี้) ดูการแปลเกมจริงผ่านสไปก์ CLI — ตัวแอปยังอยู่ระหว่างต่อเอนจินแปล/capture/overlay (M2–M5)

## สิ่งที่ต้องมี

- Windows 10 2004+ หรือ Windows 11, .NET SDK 10 (`dotnet --version` ต้องขึ้น `10.x`)
- เกมเปิดแบบ **Windowed / Borderless** (ไม่ใช่ Fullscreen exclusive) เช่น

```powershell
Start-Process "F:\Downloads\Lust Island Village\LustIslandVillage.exe" -ArgumentList '--windowed','--resolution','1280x720'
```

- AI อย่างน้อย 1 ทาง:
  - **LM Studio** — เปิด Local Server ที่พอร์ต 1235 และโหลดโมเดลไว้ (ทดสอบแล้ว: `google/gemma-4-e4b`)
  - **OpenRouter** — API key จาก openrouter.ai (ไม่ต้องมีคีย์ก็ดูรายการโมเดลได้ แต่แปลจริงต้องมี)

## ส่วนที่ 1 — หน้าตั้งค่า MokLingo (ใช้งานได้ตอนนี้)

**1. เปิดแอป**

```powershell
dotnet run --project src/MokLingo.App
```

ได้หน้าต่าง "MokLingo — ตั้งค่าและจัดการ" · ถ้าอยากเริ่มแบบซ่อนใน System Tray ให้เติม `-- --tray` ต่อท้าย

```powershell
dotnet run --project src/MokLingo.App -- --tray
```

**2. ตั้ง LM Studio (ในเครื่องนี้)**

1. เมนูซ้าย **ผู้ให้บริการ AI** → เลือก **LM Studio (เครื่องนี้)**
2. กด **ทดสอบ & ดึงรายการโมเดล** → ขึ้น `เชื่อมต่อสำเร็จ • 1 โมเดลข้อความ (เรียงตามชื่อ) • … ms`
3. โมเดลถูกเลือกให้อัตโนมัติ (`google/gemma-4-e4b`) และตั้งเป็นผู้ให้บริการเริ่มต้น (ข้อความ + Vision) ให้เอง — ดูบรรทัดเขียวใต้ checkbox

**3. หรือตั้ง OpenRouter**

1. เลือก **OpenRouter** ในรายการซ้าย → วางคีย์ในช่อง **API Key**
2. กด **ทดสอบ & ดึงรายการโมเดล** → ขึ้น `เชื่อมต่อสำเร็จ • 472 โมเดลข้อความ (เรียงตามชื่อ) • … ms` แล้วรายการโมเดลจะเปิดให้เลย
3. พิมพ์ค้นหา เช่น `claude` → `พบ 38 จาก 472 โมเดล` → คลิกโมเดลที่ต้องการ
4. ระบบจะตั้ง OpenRouter เป็นผู้ให้บริการเริ่มต้นให้อัตโนมัติ (checkbox ติด + บรรทัดเขียว `ผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ: OpenRouter · anthropic/claude-fable-5`)

**4. บันทึก**

กด **บันทึก (Ctrl+S)** → footer เขียว `บันทึกแล้ว • HH:mm:ss • C:\Users\<ชื่อ>\AppData\Local\MokLingo\settings.json`

- ถ้าขึ้น footer เหลือง `บันทึกแล้ว • … — ยังไม่พร้อมแปล: …` = บันทึกแล้วแต่ยังขาดอย่าง เช่น ยังไม่ได้ใส่ API Key หรือยังไม่ได้เลือกโมเดล → แก้ตามข้อความ (ชี้ที่ข้อความเพื่อดูรายการเต็ม)

**5. หน้าอื่น ๆ**

- **Overlay** — ฟอนต์/ขนาด/การ์ด/สี พร้อม preview สด (ค่าเริ่มต้น: ฟอนต์ขนาดเท่าข้อความต้นฉบับ, สุ่มสีพื้นหลังจากเกม)
- **คำศัพท์เฉพาะ** — เพิ่มคำแปลบังคับต่อเกม (เลือกเกม `* (ทุกเกม)` หรือชื่อ exe) + นำเข้า/ส่งออก CSV
- **การแปล & Engine** — โหมดการแปล, Vision, batch, prompt, ค่า detection (ขั้นสูง)
- **ปุ่มลัด** — บันทึกค่าไว้ก่อน (ยังไม่ลงทะเบียนกับ Windows จริง จนกว่าเอนจินจะต่อเสร็จ)

**6. ปิด / ออก**

ปิดหน้าต่าง = ซ่อนลง System Tray · ออกจากโปรแกรมจริง: คลิกขวาไอคอน **MokLingo** ใน tray → **ออกจากโปรแกรม**

**ไฟล์ข้อมูล** (ในเครื่องนี้เท่านั้น): `%LOCALAPPDATA%\MokLingo\settings.json` · `secrets.dat` (คีย์ API เข้ารหัส DPAPI) · `logs\app-yyyyMMdd.log`

## ส่วนที่ 2 — ดูการแปลเกมจริงตอนนี้ (สไปก์ P0, ชั่วคราว)

> แอป MokLingo ยังไม่ต่อเอนจินแปล/capture/overlay (จะมาใน M2–M5) — ระหว่างนี้ดูของจริงได้จากสไปก์ CLI ซึ่งใช้ LM Studio ที่ `http://localhost:1235/v1` + โมเดล `google/gemma-4-e4b` และไม่ใช้ค่าจากหน้า Settings

**1. เตรียม:** เปิด LM Studio (server 1235 + โหลดโมเดล) และเปิดเกมแบบ windowed (คำสั่งในหัวข้อ "สิ่งที่ต้องมี")

**2. รันสไปก์** (จากโฟลเดอร์โปรเจกต์)

```powershell
dotnet build spike/MokLingo.Spike/MokLingo.Spike.csproj
$exe = "spike\MokLingo.Spike\bin\Debug\net10.0-windows10.0.19041.0\MokLingo.Spike.exe"
& $exe --target LustIslandVillage.exe --seconds 40 --overlay --ocr --llm --dump --foreground --hide-console --hi-focus 100 --hi-stable 100 --out spike/out --log spike/out/e2e.log
```

ได้: overlay วาดคำแปลไทยทับข้อความในเกม (เมนูหลัก / หน้า Settings) ประมาณ 40 วินาที แล้วปิดเอง

- ภาพผลลัพธ์ไว้ตรวจย้อนหลัง: `spike\out\annotated_text_*.png`
- log: `spike\out\e2e.log`
- ดูรายชื่อหน้าต่างที่จับได้: `& $exe --list`

## ข้อควรรู้

- **Fullscreen exclusive จับภาพ/วาดทับไม่ได้** → ตั้งเกมเป็น Windowed หรือ Borderless
- สไปก์จะดึงหน้าต่างเกมขึ้นหน้าเอง (`--foreground`) — ระหว่างรันอย่าสลับไปหน้าต่างอื่น ไม่งั้น overlay จะไม่ตรงจอที่เห็น
- สไปก์เป็นโค้ดทดลอง: ไม่มี cache, ไม่ใช้ glossary/ค่าจาก Settings, แบ่ง batch 10 บรรทัดตายตัว
- โมเดล `google/gemma-4-e4b` บางครั้งใช้เวลา reason นาน 8–23 วินาทีต่อคำขอ (ปกติ ~1.6–2.1 วินาที) และบางครั้งแปล "ON" ผิดเป็น "ปิด" — เป็นคุณภาพโมเดล ไม่ใช่บั๊กแอป
- **หน้า Settings ใช้ได้จริงเฉพาะส่วนจัดการ/บันทึกค่า** — ปุ่มลัด, โหมดการแปล, Overlay ที่บันทึกไว้ จะมีผลเมื่อต่อเอนจินใน M2–M5
- กดบันทึกแล้วขึ้นเตือนเรื่อง LM Studio ทั้งที่ใช้ OpenRouter → ดูบรรทัดใต้ checkbox ว่าผู้ให้บริการเริ่มต้นคือใคร แล้วเลือกโมเดลให้ผู้ให้บริการที่ต้องการ (ระบบจะตั้งเป็นค่าเริ่มต้นให้เอง) หรือติ๊ก "ใช้เป็นผู้ให้บริการเริ่มต้น" ในหน้า provider นั้น
