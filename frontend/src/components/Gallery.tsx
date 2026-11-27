"use client";

import { useRef, useState } from "react";
import type { ImageUrls } from "@/lib/types";
import { CloseIcon, HangerIcon } from "./Icons";

/** Gallery ảnh: vuốt (scroll-snap, không cần thư viện), thumbnail trên desktop, bấm để phóng to (mục 5.3). */
export function Gallery({ images, title, overlay }: { images: ImageUrls[]; title: string; overlay?: React.ReactNode }) {
  const track = useRef<HTMLDivElement>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  const [index, setIndex] = useState(0);
  const total = Math.max(images.length, 1);

  const onScroll = () => {
    const el = track.current;
    if (!el) return;
    setIndex(Math.round(el.scrollLeft / el.clientWidth));
  };

  const goTo = (i: number) => {
    const el = track.current;
    if (!el) return;
    el.scrollTo({ left: i * el.clientWidth, behavior: "smooth" });
    setIndex(i);
  };

  const open = () => {
    if (images.length > 0) dialog.current?.showModal();
  };

  return (
    <div className="gallery">
      <div className="gallery-main">
        {overlay && <div className="gallery-overlay only-mobile">{overlay}</div>}
        <div className="gallery-track" ref={track} onScroll={onScroll} aria-roledescription="carousel" aria-label={`Ảnh của ${title}`}>
          {images.length === 0 ? (
            <div className="gallery-slide placeholder ph-3" role="img" aria-label="Chưa có ảnh">
              <HangerIcon size={96} strokeWidth={1.2} />
            </div>
          ) : (
            images.map((img, i) => (
              <button key={img.large} type="button" className="gallery-slide" onClick={open} aria-label={`Phóng to ảnh ${i + 1}`}>
                {/* eslint-disable-next-line @next/next/no-img-element */}
                <img
                  src={img.medium}
                  srcSet={`${img.small} 300w, ${img.medium} 800w, ${img.large} 1200w`}
                  sizes="(min-width: 1024px) 45vw, 100vw"
                  alt={i === 0 ? title : `${title} – ảnh ${i + 1}`}
                  width={img.width}
                  height={img.height}
                  loading={i === 0 ? "eager" : "lazy"}
                  fetchPriority={i === 0 ? "high" : "auto"}
                  decoding="async"
                />
              </button>
            ))
          )}
        </div>
        <span className="gallery-counter" aria-live="polite">
          {Math.min(index + 1, total)} / {total}
        </span>
      </div>

      {images.length > 1 && (
        <div className="gallery-thumbs hide-mobile">
          {images.map((img, i) => (
            <button key={img.small} type="button" onClick={() => goTo(i)} aria-current={i === index} aria-label={`Xem ảnh ${i + 1}`}>
              {/* eslint-disable-next-line @next/next/no-img-element */}
              <img src={img.small} alt="" loading="lazy" decoding="async" />
            </button>
          ))}
        </div>
      )}

      <dialog ref={dialog} className="lightbox" aria-label="Ảnh phóng to" onClick={(e) => e.target === e.currentTarget && dialog.current?.close()}>
        {images[index] && (
          // eslint-disable-next-line @next/next/no-img-element
          <img src={images[index].large} alt={title} />
        )}
        <button type="button" className="icon-btn" onClick={() => dialog.current?.close()} aria-label="Đóng">
          <CloseIcon />
        </button>
      </dialog>
    </div>
  );
}
