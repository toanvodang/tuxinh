import type { Metadata } from "next";
import { NotificationsList } from "@/components/engagement/NotificationsList";

export const metadata: Metadata = { title: "Thông báo", robots: { index: false, follow: false } };

export default function NotificationsPage() {
  return (
    <div className="container">
      <div className="account-layout">
        <NotificationsList />
      </div>
    </div>
  );
}
