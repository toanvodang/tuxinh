import type { Metadata } from "next";
import { SavedPage } from "@/components/engagement/SavedPage";

export const metadata: Metadata = { title: "Tin đã lưu", robots: { index: false, follow: false } };

export default function SavedListingsPage() {
  return (
    <div className="container">
      <div className="account-layout">
        <SavedPage />
      </div>
    </div>
  );
}
