"use client";

import { useRef, useState, type KeyboardEvent } from "react";
import type { ImageUrls } from "@/lib/types";
import { ChevronLeftIcon, ChevronRightIcon, CloseIcon, HangerIcon } from "./Icons";

/**
 * Gallery ảnh: vuốt (scroll-snap, không cần thư viện), nút ‹ › + thumbnail trên desktop, bấm để phóng to (mục 5.3).
 * Lightbox đổi được ảnh bằng nút ‹ › và phím ← →; đóng lightbox thì gallery đứng ở đúng ảnh vừa xem.
 */
export function Gallery({ images, title, overlay }: { images: ImageUrls[]; title: string; overlay?: React.ReactNode }) {
  const track = useRef<HTMLDivElement>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  const [index, setIndex] = useState(0);
  const total = Math.max(images.length, 1);
  const many = images.length > 1;

  const onScroll = () => {
    const el = track.current;
    if (!el) return;
    setIndex(Math.round(el.scrollLeft / el.clientWidth));
  };

  const goTo = (i: number, smooth = true) => {
    // Quay vòng (ảnh cuối → ảnh đầu): nút ‹ › không bao giờ bị disable, nên không làm mất focus bàn phím.
    const n = images.length;
    if (n === 0) return;
    const next = ((i % n) + n) % n;
    const el = track.current;
    if (el) el.scrollTo({ left: next * el.clientWidth, behavior: smooth ? "smooth" : "instant" });
    setIndex(next);
  };

  const open = (i: number) => {
    if (images.length === 0) return;
    setIndex(i);
    dialog.current?.showModal();
  };

  // ← → khi đang focus trong gallery hoặc lightbox.
  const onKeyDown = (e: KeyboardEvent, inLightbox: boolean) => {
    if (!many) return;
    if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
    e.preventDefault();
    // Trong lightbox gallery bị che → đổi ảnh không cần hiệu ứng cuộn.
    goTo(index + (e.key === "ArrowRight" ? 1 : -1), !inLightbox);
  };

  return (
    <div className={many ? "gallery has-thumbs" : "gallery"}>
      <div className="gallery-main" onKeyDown={(e) => onKeyDown(e, false)}>
        {overlay && <div className="gallery-overlay only-mobile">{overlay}</div>}
        <div className="gallery-track" ref={track} onScroll={onScroll} aria-roledescription="carousel" aria-label={`Ảnh của ${title}`}>
          {images.length === 0 ? (
            <div className="gallery-slide placeholder ph-3" role="img" aria-label="Chưa có ảnh">
              <HangerIcon size={96} strokeWidth={1.2} />
            </div>
          ) : (
            images.map((img, i) => (
              <button key={img.large} type="button" className="gallery-slide" onClick={() => open(i)} aria-label={`Phóng to ảnh ${i + 1}`}>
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
        {many && (
          <>
            <button type="button" className="gallery-nav prev hide-mobile" onClick={() => goTo(index - 1)} aria-label="Ảnh trước">
              <ChevronLeftIcon size={22} />
            </button>
            <button type="button" className="gallery-nav next hide-mobile" onClick={() => goTo(index + 1)} aria-label="Ảnh sau">
              <ChevronRightIcon size={22} />
            </button>
          </>
        )}
        <span className="gallery-counter" aria-live="polite">
          {Math.min(index + 1, total)} / {total}
        </span>
      </div>

      {many && (
        <div className="gallery-thumbs hide-mobile">
          {images.map((img, i) => (
            <button key={img.small} type="button" onClick={() => goTo(i)} aria-current={i === index} aria-label={`Xem ảnh ${i + 1}`}>
              {/* eslint-disable-next-line @next/next/no-img-element */}
              <img src={img.small} alt="" loading="lazy" decoding="async" />
            </button>
          ))}
        </div>
      )}

      <dialog
        ref={dialog}
        className="lightbox"
        aria-label="Ảnh phóng to"
        onClick={(e) => e.target === e.currentTarget && dialog.current?.close()}
        onKeyDown={(e) => onKeyDown(e, true)}
      >
        {images[index] && (
          // eslint-disable-next-line @next/next/no-img-element
          <img src={images[index].large} alt={index === 0 ? title : `${title} – ảnh ${index + 1}`} />
        )}
        {many && (
          <>
            <button type="button" className="lightbox-nav prev" onClick={() => goTo(index - 1, false)} aria-label="Ảnh trước">
              <ChevronLeftIcon size={26} />
            </button>
            <button type="button" className="lightbox-nav next" onClick={() => goTo(index + 1, false)} aria-label="Ảnh sau">
              <ChevronRightIcon size={26} />
            </button>
            <span className="lightbox-counter" aria-live="polite">
              {index + 1} / {images.length}
            </span>
          </>
        )}
        <button type="button" className="icon-btn" onClick={() => dialog.current?.close()} aria-label="Đóng">
          <CloseIcon />
        </button>
      </dialog>
    </div>
  );
}
