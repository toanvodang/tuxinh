// Điểm khởi động của image web: chạy server Next (standalone) và tự "làm nóng" các trang ISR.
//
// Vì sao cần: lúc build trong CI không có API nên HTML đóng sẵn trong image là trang TRỐNG. Next đưa bản đó cho
// người vào đầu tiên rồi mới dựng lại ở nền → sau mỗi lần deploy / reboot VPS / container khởi động lại, người
// đầu tiên (có thể là Googlebot) thấy trang chủ không có tin. Script này tự gọi trước để Next dựng lại bằng dữ liệu thật.
//
// Gọi 127.0.0.1 chứ KHÔNG gọi localhost: trên Alpine, localhost có thể ra ::1 (IPv6) trong khi Next chỉ nghe IPv4.

const port = process.env.PORT ?? "3000";
const web = `http://127.0.0.1:${port}`;
const apiUrl = process.env.API_URL ?? "http://localhost:5080";
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function get(url) {
  try {
    const res = await fetch(url, { signal: AbortSignal.timeout(15000) });
    return { ok: res.ok, body: await res.text() };
  } catch {
    return { ok: false, body: "" };
  }
}

async function warm() {
  // 1. Chờ API sẵn sàng (tối đa ~3 phút).
  let apiReady = false;
  for (let i = 0; i < 60 && !apiReady; i++) {
    apiReady = (await get(`${apiUrl}/health/ready`)).ok;
    if (!apiReady) await sleep(3000);
  }
  if (!apiReady) {
    console.warn("[warm] API chưa sẵn sàng sau 3 phút, bỏ qua làm nóng.");
    return;
  }

  // 2. Lần gọi đầu nhận bản build (trống) và kích hoạt dựng lại nền; lặp tới khi trang chủ có tin.
  //    DB không có tin nào thì vòng lặp tự dừng sau ~1 phút, không sao.
  for (let i = 0; i < 20; i++) {
    const home = await get(`${web}/`);
    if (home.ok && home.body.includes('class="card')) {
      console.log("[warm] Trang chủ đã có dữ liệu.");
      break;
    }
    await sleep(3000);
  }
  await get(`${web}/sitemap.xml`);
}

warm().catch((error) => console.warn("[warm] Lỗi làm nóng:", error));
await import("./server.js");
