import type { Metadata } from "next";
import { MyListings } from "@/components/sell/MyListings";

export const metadata: Metadata = { title: "Tin của tôi", robots: { index: false, follow: false } };

export default async function MyListingsPage({ searchParams }: PageProps<"/tin-cua-toi">) {
  const raw = (await searchParams)["da-gui"];
  const seq = Number(Array.isArray(raw) ? raw[0] : raw);
  return (
    <div className="container">
      <div className="account-layout">
        <MyListings submittedSeq={Number.isSafeInteger(seq) && seq > 0 ? seq : null} />
      </div>
    </div>
  );
}
