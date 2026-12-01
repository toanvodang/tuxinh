import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";
import { RichText } from "@/components/RichText";
import { api } from "@/lib/api";
import { formatDate } from "@/lib/format";
import { stripTitle } from "@/lib/text";

export const revalidate = 3600;

export async function generateMetadata({ params }: PageProps<"/[page]/phien-ban/[version]">): Promise<Metadata> {
  const { page, version } = await params;
  return { title: `${page} — phiên bản ${version}`, robots: { index: false, follow: true }, alternates: { canonical: `/${page}` } };
}

/** Phiên bản cũ của văn bản (mục 7.2): người dùng xem lại bản họ đã đồng ý. */
export default async function PageVersion({ params }: PageProps<"/[page]/phien-ban/[version]">) {
  const { page: slug, version } = await params;
  const v = Number(version);
  if (!Number.isSafeInteger(v) || v < 1) notFound();
  const page = await api.page(slug, v);
  if (!page) notFound();
  return (
    <article className="container prose page-body">
      <p className="status-banner">
        Bạn đang xem phiên bản {page.version} ({formatDate(page.publishedAt)}). <Link href={`/${slug}`}>Xem bản hiện hành</Link>
      </p>
      <h1>{page.title}</h1>
      <RichText text={stripTitle(page.body, page.title)} />
    </article>
  );
}
