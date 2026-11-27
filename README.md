# Order Management API — PT Adaya Solusi Teknologi Test

Prototype REST API menggunakan **ASP.NET Core 8, EF Core 8, dan SQL Server**. Fokus desain adalah menjaga konsistensi stock dan status saat request berjalan bersamaan.

## Prasyarat
- .NET 8 SDK
- SQL Server 2019/2022 atau SQL Server Express
- (Opsional) Visual Studio 2022 / VS Code

## Menjalankan aplikasi
1. Buat database kosong bernama `OrderManagementDb` di SQL Server.
2. Sesuaikan `ConnectionStrings:DefaultConnection` pada `appsettings.json` (atau gunakan environment variable `ConnectionStrings__DefaultConnection`).
3. Jalankan script `Data/schema.sql` pada database tersebut.
4. Jalankan:
   ```bash
   dotnet restore
   dotnet run
   ```
5. Swagger tersedia saat environment Development. Endpoint health: `GET /health`.

Script schema dipakai sebagai artefak persistensi yang diminta soal. Project tidak menjalankan `EnsureCreated` otomatis agar aplikasi tidak diam-diam mengubah schema database.

## Endpoint
| Method | Endpoint | Keterangan |
|---|---|---|
| POST | `/api/orders` | Buat order; wajib header `Idempotency-Key` |
| GET | `/api/orders/{id}` | Detail order |
| GET | `/api/orders?status=Pending&customerId=1&from=2026-01-01&to=2026-12-31&page=1&pageSize=20` | Filter + pagination |
| PATCH | `/api/orders/{id}/status` | Update status selain Cancelled |
| POST | `/api/orders/{id}/cancel` | Cancel dan restore stock |

Contoh body create:
```json
{
  "customerId": 101,
  "items": [ { "productId": 1, "quantity": 2 }, { "productId": 2, "quantity": 1 } ],
  "shippingAddress": "Jl. Merdeka No. 10, Bandung"
}
```

Contoh update status: `{ "status": "Confirmed" }`.

## Strategi concurrency dan alasan pemilihan

### 1. Stock deduction (atomic SQL)
Setiap baris stock dikurangi menggunakan satu statement bersyarat:
```sql
UPDATE Products
SET StockQuantity = StockQuantity - @quantity
WHERE Id = @productId AND StockQuantity >= @quantity;
```
Jika jumlah row terpengaruh bukan satu, stock tidak cukup dan transaksi dibatalkan. Operasi `UPDATE` memperoleh lock yang dikelola SQL Server; dua transaksi tidak dapat sama-sama mengurangi stock yang sama melewati batas. Check constraint `StockQuantity >= 0` menjadi lapisan pertahanan tambahan. Semua pengurangan, item order, order, dan idempotency record berada dalam satu transaksi.

### 2. Status update (optimistic concurrency)
Kolom SQL Server `rowversion` dipetakan sebagai concurrency token EF Core. Jika dua admin membaca versi yang sama, hanya satu `UPDATE` yang cocok dengan rowversion lama. Admin lainnya mendapat HTTP 409 `ORDER_CONCURRENCY_CONFLICT`. Cancel mengembalikan stock dan mengubah status dalam transaksi yang sama; bila rowversion conflict, seluruh transaksi termasuk restore stock di-rollback.

### 3. Idempotency, termasuk dua POST serentak
Client mengirim `Idempotency-Key`. Tabel `IdempotencyRecords` memiliki unique index pada key dan menyimpan SHA-256 payload. Insert key dilakukan di awal transaksi. Unique index SQL Server menjadi arbiter saat dua request dengan key sama tiba bersamaan: hanya satu insert dapat commit. Request kedua membaca hasil request pertama dan mengembalikan order yang sama. Key yang dipakai untuk payload berbeda mendapat 409. Request yang sama persis tidak membuat order kedua.

## Dua race condition tambahan dan mitigasinya
1. **Cancel vs confirm/shipped:** keduanya memakai rowversion dan transaksi. Hanya satu transisi status yang dapat commit; transaksi loser rollback sehingga tidak ada restore stock ganda.
2. **Dua item dalam order/request mengacu product sama:** item request digabung berdasarkan `ProductId` sebelum pengurangan stock. Mencegah validasi stock dilakukan terpisah untuk product yang sama dan mencegah order item duplikat yang tidak perlu.
3. **Cancel berulang (bonus):** setelah cancel pertama commit, status menjadi terminal. Request cancel berikutnya ditolak sebelum restore stock; jika request berbarengan, rowversion conflict menggagalkan salah satu transaksi.

## Validasi dan error response
Semua error memakai format konsisten:
```json
{ "code": "INSUFFICIENT_STOCK", "message": "Stock product ... tidak mencukupi.", "correlationId": "...", "details": null }
```
HTTP status utama: 400 validasi/request, 404 data tidak ditemukan, 409 konflik stock/idempotency/transisi/concurrency, 500 error server. ASP.NET Core model validation aktif melalui `[ApiController]`.

## Logging
Menggunakan `ILogger` (Console + Debug provider, mudah diganti Serilog/Application Insights). Middleware membuat/menerima `X-Correlation-ID`, mengembalikannya pada response, dan menambahkan scope pada log. Order create/cancel dan error dicatat tanpa menulis payload sensitif.

## Testing
Test project terpisah ada pada folder `tests/OrderManagementApi.Tests`. Unit test menguji aturan transisi. SQL Server concurrency integration test menggunakan connection string environment variable `ORDER_TEST_CONNECTION`; test akan langsung selesai tanpa menjalankan skenario SQL Server bila variable tidak diisi. Test tersebut membuat dua request deduction masing-masing 10 unit terhadap stock 15 dan memverifikasi hanya satu yang berhasil serta stock akhir 5.

## Catatan prototype
- AuthN/AuthZ admin/customer, payment, shipping integration, retry policy, outbox, dan retention idempotency belum termasuk scope soal.
- Endpoint list memakai tanggal UTC untuk filtering. Kirim ISO-8601 dengan offset agar interpretasi zona waktu eksplisit.
- Untuk deployment production, gunakan secret manager/environment variable, HTTPS, structured log sink, monitoring, dan migration pipeline terkontrol.
