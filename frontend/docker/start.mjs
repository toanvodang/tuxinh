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
const MAX_PAGES = 500;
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
  //    Bản build chỉ được coi là cũ sau `revalidate` (60 giây) → chờ tối đa ~2 phút. DB không có tin thì tự dừng, không sao.
  let homeReady = false;
  for (let i = 0; i < 40 && !homeReady; i++) {
    const home = await get(`${web}/`);
    homeReady = home.ok && home.body.includes('class="card');
    if (!homeReady) await sleep(3000);
  }
  console.log(homeReady ? "[warm] Trang chủ đã có dữ liệu." : "[warm] Trang chủ chưa có tin sau 2 phút (DB trống?).");
  // 3. Các trang ISR khác (trang tĩnh CMS, danh mục, tin, shop) cũng mang bản build trống: gọi hết URL trong sitemap.
  //    Mỗi trang chỉ cần 1 lần gọi để kích hoạt dựng lại nền. Giới hạn số trang + chạy 4 luồng để không đè server.
  //    sitemap.xml cũng là ISR dựng lúc build (không có API) → lần gọi đầu nhận bản cũ; gọi lại tới khi có thêm URL.
  const locCount = (body) => (body.match(/<loc>/g) ?? []).length;
  let sitemap = await get(`${web}/sitemap.xml`);
  const firstCount = locCount(sitemap.body);
  for (let i = 0; i < 10; i++) {
    await sleep(2000);
    sitemap = await get(`${web}/sitemap.xml`);
    if (locCount(sitemap.body) > firstCount) break;
  }
  const paths = [...sitemap.body.matchAll(/<loc>([^<]+)<\/loc>/g)]
    .map((m) => {
      try {
        const u = new URL(m[1].trim());
        return u.pathname + u.search;
      } catch {
        return null;
      }
    })
    .filter((p) => p && p !== "/")
    .slice(0, MAX_PAGES);
  let next = 0;
  const worker = async () => {
    while (next < paths.length) await get(web + paths[next++]);
  };
  await Promise.all(Array.from({ length: 4 }, worker));
  console.log(`[warm] Đã gọi trước ${paths.length} trang trong sitemap.`);
}

warm().catch((error) => console.warn("[warm] Lỗi làm nóng:", error));
await import("./server.js");
