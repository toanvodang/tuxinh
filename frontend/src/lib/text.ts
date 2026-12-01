/** Bỏ dấu tiếng Việt + chữ thường để so khớp: "Hà Nội" → "ha noi", "Đà Nẵng" → "da nang". Khớp logic backend. */
export function normalizeVi(input: string): string {
  return input
    .toLowerCase()
    .replace(/đ/g, "d")
    .normalize("NFD")
    .replace(/[̀-ͯ]/g, "")
    .replace(/\s+/g, " ")
    .trim();
}

/** Nội dung trang tĩnh thường bắt đầu bằng "# Tiêu đề" trùng tiêu đề trang: bỏ dòng đó cho khỏi lặp. */
export function stripTitle(body: string, title: string): string {
  const [first, ...rest] = body.split("\n");
  return first.replace(/^#\s+/, "").trim() === title.trim() ? rest.join("\n") : body;
}
