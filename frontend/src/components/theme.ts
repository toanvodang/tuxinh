export const THEME_STORAGE_KEY = "tx-theme";
export type ThemePreference = "system" | "light" | "dark";

/**
 * Chạy trong <head> TRƯỚC khi trình duyệt vẽ trang: đặt data-theme ngay từ đầu,
 * nên không có cảnh trang hiện sáng rồi mới chuyển tối (mục 9.3).
 * Mặc định "Theo hệ thống". Người đã đăng nhập sẽ đồng bộ theo tài khoản (mốc 3).
 */
export const themeInitScript = `(function(){try{var k='${THEME_STORAGE_KEY}';var p=localStorage.getItem(k);if(p!=='light'&&p!=='dark')p='system';var d=p==='dark'||(p==='system'&&window.matchMedia('(prefers-color-scheme: dark)').matches);var e=document.documentElement;e.dataset.theme=d?'dark':'light';e.dataset.themePref=p;}catch(_){}})();`;
