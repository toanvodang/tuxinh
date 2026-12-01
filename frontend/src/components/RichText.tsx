import { Fragment } from "react";

/**
 * Hiển thị nội dung trang tĩnh (Điều khoản, Quy chế...). Đánh dấu tối giản, KHÔNG nhận HTML (React tự escape → không XSS):
 * "# " tiêu đề, "## " / "### " mục, "- " gạch đầu dòng, "1. " danh sách số, **chữ đậm**, dòng trống = đoạn mới.
 */
export function RichText({ text }: { text: string }) {
  const blocks: React.ReactNode[] = [];
  const lines = text.replace(/\r\n/g, "\n").split("\n");
  let i = 0;
  while (i < lines.length) {
    const line = lines[i].trimEnd();
    if (!line.trim()) {
      i++;
      continue;
    }

    const heading = /^(#{1,3})\s+(.*)$/.exec(line);
    if (heading) {
      const level = heading[1].length;
      const content = inline(heading[2]);
      // Trang đã có <h1> riêng: "#" trong nội dung hiển thị như h2.
      blocks.push(level <= 2 ? <h2 key={i}>{content}</h2> : <h3 key={i}>{content}</h3>);
      i++;
      continue;
    }

    const bullet = /^\s*[-*]\s+/;
    const numbered = /^\s*\d+[.)]\s+/;
    if (bullet.test(line) || numbered.test(line)) {
      const ordered = numbered.test(line);
      const re = ordered ? numbered : bullet;
      const items: string[] = [];
      while (i < lines.length && re.test(lines[i])) {
        items.push(lines[i].replace(re, ""));
        i++;
      }
      const children = items.map((t, k) => <li key={k}>{inline(t)}</li>);
      blocks.push(ordered ? <ol key={i}>{children}</ol> : <ul key={i}>{children}</ul>);
      continue;
    }

    const para: string[] = [];
    while (i < lines.length && lines[i].trim() && !/^#{1,3}\s/.test(lines[i]) && !bullet.test(lines[i]) && !numbered.test(lines[i])) {
      para.push(lines[i].trim());
      i++;
    }
    blocks.push(
      <p key={i}>
        {para.map((p, k) => (
          <Fragment key={k}>
            {k > 0 && <br />}
            {inline(p)}
          </Fragment>
        ))}
      </p>,
    );
  }
  return <>{blocks}</>;
}

function inline(text: string): React.ReactNode {
  const parts = text.split(/(\*\*[^*]+\*\*)/g);
  return parts.map((p, k) => (p.startsWith("**") && p.endsWith("**") && p.length > 4 ? <strong key={k}>{p.slice(2, -2)}</strong> : p));
}
