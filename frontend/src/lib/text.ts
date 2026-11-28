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
