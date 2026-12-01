# تشغيل السيستم لأكتر من جيم (بيع لعملاء متعددين)

## الفكرة
- **كود واحد + سيرفر واحد + داتابيز منفصلة لكل جيم.**
- بيانات كل جيم (العملاء، الفلوس، الموظفين) في داتابيز لوحدها → مفيش أي احتمال جيم يشوف بيانات جيم تاني.
- التوكن بتاع موظف في جيم مينفعش يتستخدم في جيم تاني (السيرفر بيرفضه).
- صور كل جيم في فولدر لوحده: `wwwroot/uploads/{اسم-الجيم}/...`
- تقدر **توقف** جيم أو تحدد **تاريخ انتهاء اشتراكه** من الإعدادات — بعده السيستم يقفل عنده برسالة "اشتراك الجيم متوقف" لحد ما يجدد.

> لو مفيش قسم `Tenants` في الإعدادات، السيستم بيشتغل زي الأول بالظبط (جيم واحد على `DefaultConnection`).

---

## إضافة جيم جديد (5 دقايق)

### 1) داتابيز فاضية
اعمل داتابيز جديدة على الاستضافة (SmarterASP / site4now) وخد الـ connection string.

### 2) سطر في `appsettings.Production.json` على السيرفر
```json
{
  "Jwt": { "Key": "...", "ExpirationMinutes": 480 },

  "Tenants": {
    "powergym": {
      "Name": "Power Gym",
      "ConnectionString": "Data Source=...;Initial Catalog=db_powergym;User Id=...;Password=...;Encrypt=True;TrustServerCertificate=True;",
      "ExpiresAt": "2027-01-01",
      "AdminUserName": "admin",
      "AdminPassword": "Temp#2026pg"
    },
    "goldgym": {
      "Name": "Gold Gym Nasr City",
      "ConnectionString": "...",
      "IsActive": true,
      "Hosts": [ "goldgym.vercel.app", "app.goldgym.com" ]
    }
  }
}
```
| الحقل | معناه |
|---|---|
| المفتاح (`powergym`) | اسم الجيم في السيستم — حروف إنجليزي صغيرة بدون مسافات |
| `ConnectionString` | داتابيز الجيم (إجباري) |
| `ExpiresAt` | آخر يوم في اشتراكه (اختياري) |
| `IsActive` | `false` = إيقاف فوري (اختياري) |
| `Hosts` | دومينات الجيم لو مش هتستخدم `REACT_APP_GYM` (اختياري) |
| `AdminUserName` / `AdminPassword` | أول حساب أدمن للجيم ده — **هيُطلب منه يغيّر الباسورد أول دخول** |

> ⚠️ لما تفعّل `Tenants`، **الجيم الحالي لازم يتضاف كمان** كواحد منهم (بنفس الـ connection string بتاعه):
> ```json
> "Tenants": { "main": { "ConnectionString": "<نفس DefaultConnection الحالي>" }, ... }
> ```
> وفي الواجهة بتاعته حط `REACT_APP_GYM=main`.

### 3) واجهة للجيم على Vercel / Netlify
- اعمل مشروع جديد من **نفس الريبو** (gym.react).
- في Environment Variables حط: `REACT_APP_GYM=powergym`
- Deploy. خلاص — `powergym.vercel.app` بقى سيستم الجيم الجديد.

### 4) Restart للموقع على الاستضافة
أول طلب هيعمل كل الجداول + حساب الأدمن تلقائيًا.

---

## تجديد / إيقاف جيم
- غيّر `ExpiresAt` أو `IsActive` في الملف واحفظ — **بيسري خلال ثواني من غير Restart**.

---

## بعد الرفع: علشان السيرفر يبقى سريع
1. **Ping كل 5 دقايق** على `https://<api>/health` من [cron-job.org](https://cron-job.org) أو UptimeRobot (مجاني).
   الاستضافة المشتركة بتنيّم الموقع بعد ~20 دقيقة خمول، وأول طلب بعدها بياخد 10-30 ثانية. الـ ping بيمنع ده.
2. على لوحة SmarterASP لو متاح: **Application Pool → Idle Time-out = 0** و **Always Running**.
3. `/health` بيرجع `ready: true` لما كل الداتابيزات تكون جاهزة.

---

## قائمة أمان قبل البيع ✅
- [ ] غيّر باسورد `admin` في كل جيم بعد أول دخول (السيستم بيجبره).
- [ ] `SeedAdmin:ResetPassword` = `false` (كانت `true` = الباسورد بيرجع `123456aA` مع كل Restart!).
- [ ] غيّر `Jwt:Key` لقيمة عشوائية طويلة (64 حرف) — وأي تغيير هيخرج كل المستخدمين مرة واحدة.
- [ ] لو `appsettings.Production.json` اترفع على GitHub قبل كده في أي commit:
      غيّر **باسورد الداتابيز** و **Jwt:Key** فورًا (اتأكد بـ `git log --all -- appsettings.Production.json`).
- [ ] الأفضل: حط الأسرار في Environment Variables على الاستضافة بدل الملف
      (`ConnectionStrings__DefaultConnection`, `Jwt__Key`, `Tenants__powergym__ConnectionString` ...).
