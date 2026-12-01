import type { Metadata } from "next";
import { AdminShell } from "@/components/admin/AdminShell";

export const metadata: Metadata = { title: "Quản trị", robots: { index: false, follow: false } };

export default function AdminLayout({ children }: LayoutProps<"/quan-tri">) {
  return <AdminShell>{children}</AdminShell>;
}
