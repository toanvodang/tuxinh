"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useRef, useState, type ChangeEvent, type DragEvent } from "react";
import { track } from "@/lib/analytics";
import { ApiError, apiFetch, apiUpload, loadMe, useMe } from "@/lib/client";
import { PostingClosedNote } from "./PostingClosedNote";
import { formatPrice } from "@/lib/format";
import { DELIVERY_OPTIONS, SHIPPING_FEE_OPTIONS } from "@/lib/listingQuery";
import { listingPath } from "@/lib/site";
import type { AttributeDto, CategoryDetail, CategoryTreeNode, DuplicateInfo, EditableListing, Province, SubmitResult, UploadedImage, Ward } from "@/lib/types";
import { loginUrl } from "@/lib/loginReason";
import { ProvinceCombobox } from "../ProvinceCombobox";
import { captchaEnabled, TurnstileWidget } from "./TurnstileWidget";

const MAX_IMAGES = 10;
const MAX_UPLOAD_EDGE = 2000; // thu nhỏ trên máy trước khi tải: ảnh 12 MP (~5 MB) còn ~500 KB, tải nhanh trên 4G
const AUTOSAVE_MS = 10_000; // mục 4.1: tự lưu nháp mỗi 10 giây

type Photo = {
  key: string;
  id: string | null;
  preview: string;
  status: "uploading" | "done" | "error";
  progress: number;
  error?: string;
  file?: File;
};

type Fields = {
  rootSlug: string;
  categorySlug: string;
  title: string;
  description: string;
  attributes: Record<string, string | string[]>;
  price: string;
  isNegotiable: boolean;
  provinceCode: string;
  wardCode: string;
  youtubeUrl: string;
  delivery: string[];
  shippingFee: string;
};

type DraftData = { v: 1; step: Step; fields: Fields; photos: { id: string; preview: string }[] };
type Step = 1 | 2 | 3;

const EMPTY: Fields = {
  rootSlug: "",
  categorySlug: "",
  title: "",
  description: "",
  attributes: {},
  price: "",
  isNegotiable: false,
  provinceCode: "",
  wardCode: "",
  youtubeUrl: "",
  delivery: [],
  shippingFee: "",
};

const ships = (delivery: string[]) => delivery.includes("cod") || delivery.includes("prepaid");

const STEP_OF_FIELD = (key: string): Step =>
  key === "imageIds" ? 1 : ["categorySlug", "title", "description"].includes(key) || key.startsWith("attributes.") ? 2 : 3;

/** Hàng cấm đăng (mục 4.5), hiện ngay tại form. */
const BANNED = [
  "Hàng giả, hàng nhái thương hiệu",
  "Đồ lót, đồ bơi đã qua sử dụng",
  "Mỹ phẩm, nước hoa đã mở / không rõ nguồn gốc",
  "Hàng cấm kinh doanh theo pháp luật, hàng trộm cắp",
  "Nội dung, hình ảnh phản cảm",
];

export function ListingEditor({ tree, provinces, editSeq, postingOpen }: { tree: CategoryTreeNode[]; provinces: Province[]; editSeq: number | null; postingOpen: boolean }) {
  const router = useRouter();
  const { status: authStatus, me } = useMe();
  const [ready, setReady] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [step, setStep] = useState<Step>(1);
  const [fields, setFields] = useState<Fields>(EMPTY);
  const [photos, setPhotos] = useState<Photo[]>([]);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [message, setMessage] = useState<{ text: string; link?: { href: string; label: string } } | null>(null);
  const [duplicate, setDuplicate] = useState<DuplicateInfo | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [commit, setCommit] = useState(false);
  const [captcha, setCaptcha] = useState<string | null>(null);
  const [captchaReset, setCaptchaReset] = useState(0);
  const [pendingDraft, setPendingDraft] = useState<DraftData | null>(null);
  const [savedAt, setSavedAt] = useState<Date | null>(null);
  const [editing, setEditing] = useState<EditableListing | null>(null);

  const dirty = useRef(false);
  const latest = useRef<DraftData | null>(null);
  const draftPath = editSeq ? `/my/listings/${editSeq}/draft` : "/my/drafts/new";

  // ---------------------------------------------------------------- Tải dữ liệu ban đầu

  useEffect(() => {
    loadMe(true);
  }, []);

  useEffect(() => {
    if (authStatus === "guest") router.replace(editSeq ? loginUrl(`/dang-tin?sua=${editSeq}`, "sua-tin") : loginUrl("/dang-tin", "dang-tin"));
  }, [authStatus, router, editSeq]);

  useEffect(() => {
    if (authStatus !== "user" || ready) return;
    let cancelled = false;
    (async () => {
      try {
        if (editSeq) {
          const listing = await apiFetch<EditableListing>(`/my/listings/${editSeq}`);
          if (cancelled) return;
          setEditing(listing);
          setFields(fromInput(listing, tree));
          setPhotos(listing.images.map(donePhoto));
          if (listing.draft) setPendingDraft(listing.draft.data as DraftData);
        } else {
          const draft = await apiFetch<{ data: DraftData; updatedAt: string } | null>("/my/drafts/new");
          if (cancelled) return;
          if (draft?.data?.v === 1) setPendingDraft(draft.data);
        }
        setReady(true);
      } catch (e) {
        if (!cancelled) setLoadError(e instanceof ApiError && e.problem.status === 404 ? "Không tìm thấy tin hoặc tin không sửa được nữa." : "Không tải được dữ liệu, vui lòng tải lại trang.");
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [authStatus, editSeq, ready, tree]);

  // ---------------------------------------------------------------- Tự lưu nháp

  useEffect(() => {
    latest.current = {
      v: 1,
      step,
      fields,
      photos: photos.filter((p) => p.status === "done" && p.id).map((p) => ({ id: p.id!, preview: p.preview })),
    };
  }, [step, fields, photos]);

  const saveDraft = useCallback(
    async (keepalive = false) => {
      if (!dirty.current || !latest.current) return;
      dirty.current = false;
      try {
        await apiFetch(draftPath, { method: "PUT", body: { data: latest.current }, keepalive });
        setSavedAt(new Date());
      } catch {
        dirty.current = true; // thử lại ở lượt sau
      }
    },
    [draftPath],
  );

  useEffect(() => {
    if (!ready) return;
    const timer = setInterval(() => void saveDraft(), AUTOSAVE_MS);
    const onHide = () => {
      if (document.visibilityState === "hidden") void saveDraft(true);
    };
    const onPageHide = () => void saveDraft(true);
    document.addEventListener("visibilitychange", onHide);
    window.addEventListener("pagehide", onPageHide);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", onHide);
      window.removeEventListener("pagehide", onPageHide);
    };
  }, [ready, saveDraft]);

  const update = (patch: Partial<Fields>) => {
    dirty.current = true;
    setFields((f) => ({ ...f, ...patch }));
  };

  const restoreDraft = (draft: DraftData) => {
    setFields({ ...EMPTY, ...draft.fields });
    setPhotos(draft.photos.map((p) => ({ key: p.id, id: p.id, preview: p.preview, status: "done", progress: 100 })));
    setStep(draft.step ?? 1);
    setPendingDraft(null);
  };

  const discardDraft = async () => {
    setPendingDraft(null);
    await apiFetch(draftPath, { method: "DELETE" }).catch(() => {});
  };

  // ---------------------------------------------------------------- Ảnh

  const uploadPhoto = useCallback(async (photo: Photo) => {
    if (!photo.file) return;
    const set = (patch: Partial<Photo>) => setPhotos((list) => list.map((p) => (p.key === photo.key ? { ...p, ...patch } : p)));
    set({ status: "uploading", progress: 0, error: undefined });
    try {
      const blob = await shrink(photo.file);
      const result = await apiUpload<UploadedImage>("/uploads/listing-images", blob, photo.file.name.replace(/\.\w+$/, "") + ".jpg", (progress) =>
        set({ progress }),
      );
      URL.revokeObjectURL(photo.preview);
      dirty.current = true;
      set({ id: result.id, preview: result.thumbUrl, status: "done", progress: 100, file: undefined });
    } catch (e) {
      set({ status: "error", error: e instanceof ApiError ? e.problem.title : "Tải ảnh không thành công." });
    }
  }, []);

  const addFiles = (files: FileList | File[]) => {
    const list = Array.from(files).filter((f) => f.type.startsWith("image/") || /\.(heic|heif)$/i.test(f.name));
    const room = MAX_IMAGES - photos.length;
    if (list.length > room) setMessage({ text: `Mỗi tin tối đa ${MAX_IMAGES} ảnh — đã bỏ bớt ${list.length - room} ảnh.` });
    const added: Photo[] = list.slice(0, Math.max(0, room)).map((file) => ({
      key: crypto.randomUUID(),
      id: null,
      preview: URL.createObjectURL(file),
      status: "uploading",
      progress: 0,
      file,
    }));
    setPhotos((p) => [...p, ...added]);
    // Tải 2 ảnh một lúc: nhanh hơn tải lần lượt mà không nghẽn mạng 4G.
    void (async () => {
      const queue = [...added];
      const worker = async () => {
        for (let next = queue.shift(); next; next = queue.shift()) await uploadPhoto(next);
      };
      await Promise.all([worker(), worker()]);
    })();
  };

  const onPick = (e: ChangeEvent<HTMLInputElement>) => {
    if (e.target.files) addFiles(e.target.files);
    e.target.value = ""; // chọn lại cùng ảnh vẫn nhận
  };

  const movePhoto = (from: number, to: number) => {
    if (to < 0 || to >= photos.length || from === to) return;
    dirty.current = true;
    setPhotos((list) => {
      const copy = [...list];
      const [item] = copy.splice(from, 1);
      copy.splice(to, 0, item);
      return copy;
    });
  };

  const removePhoto = (key: string) => {
    dirty.current = true;
    setPhotos((list) => {
      const photo = list.find((p) => p.key === key);
      if (photo?.preview.startsWith("blob:")) URL.revokeObjectURL(photo.preview);
      return list.filter((p) => p.key !== key);
    });
  };

  const dragFrom = useRef<number | null>(null);

  // ---------------------------------------------------------------- Danh mục + thuộc tính

  const root = tree.find((c) => c.slug === fields.rootSlug) ?? null;
  const [category, setCategory] = useState<CategoryDetail | null>(null);
  useEffect(() => {
    if (!fields.categorySlug) return;
    let cancelled = false;
    apiFetch<CategoryDetail>(`/categories/${encodeURIComponent(fields.categorySlug)}`)
      .then((c) => {
        if (!cancelled) setCategory(c);
      })
      .catch(() => {
        if (!cancelled) setCategory(null);
      });
    return () => {
      cancelled = true;
    };
  }, [fields.categorySlug]);
  const attributes = fields.categorySlug && category?.category.slug === fields.categorySlug ? category.attributes : [];

  const chooseRoot = (node: CategoryTreeNode) =>
    update({ rootSlug: node.slug, categorySlug: node.children.length === 0 ? node.slug : "", attributes: keepCommon(fields.attributes) });

  // ---------------------------------------------------------------- Khu vực

  const [wards, setWards] = useState<Ward[]>([]);
  useEffect(() => {
    if (!fields.provinceCode) return;
    let cancelled = false;
    apiFetch<Ward[]>(`/locations/provinces/${encodeURIComponent(fields.provinceCode)}/wards`)
      .then((w) => {
        if (!cancelled) setWards([...w].sort((a, b) => a.name.localeCompare(b.name, "vi")));
      })
      .catch(() => {
        if (!cancelled) setWards([]);
      });
    return () => {
      cancelled = true;
    };
  }, [fields.provinceCode]);
  const provinceWards = wards.filter((w) => w.provinceCode === fields.provinceCode);

  // ---------------------------------------------------------------- Kiểm tra từng bước (gợi ý nhanh; server mới là chốt)

  const stepErrors = (s: Step): Record<string, string> => {
    const e: Record<string, string> = {};
    if (s === 1) {
      if (!photos.some((p) => p.status === "done")) e.imageIds = "Thêm ít nhất 1 ảnh.";
      else if (photos.some((p) => p.status === "uploading")) e.imageIds = "Đợi ảnh tải xong nhé.";
    }
    if (s === 2) {
      if (!fields.categorySlug) e.categorySlug = "Chọn danh mục.";
      if (fields.title.trim().length < 5) e.title = "Tiêu đề tối thiểu 5 ký tự.";
      if (fields.description.trim().length < 10) e.description = "Mô tả tối thiểu 10 ký tự.";
      for (const a of attributes) {
        const v = fields.attributes[a.code];
        if (a.isRequired && (v === undefined || v === "" || (Array.isArray(v) && v.length === 0))) e[`attributes.${a.code}`] = `Chọn ${a.name.toLowerCase()}.`;
      }
    }
    if (s === 3) {
      const price = Number(fields.price || 0);
      if (price < 1000) e.price = "Nhập giá (tối thiểu 1.000 đ).";
      if (!fields.wardCode) e.wardCode = "Chọn phường/xã.";
      if (fields.delivery.length === 0) e.delivery = "Chọn ít nhất 1 hình thức giao hàng.";
      else if (ships(fields.delivery) && !fields.shippingFee) e.shippingFee = "Chọn ai trả phí ship.";
      if (!commit) e.acceptCommitment = "Bạn cần tích cam kết trước khi đăng tin.";
    }
    return e;
  };

  const goNext = () => {
    const e = stepErrors(step);
    setErrors(e);
    if (Object.keys(e).length === 0) {
      setStep((s) => (s < 3 ? ((s + 1) as Step) : s));
      window.scrollTo({ top: 0, behavior: "smooth" });
    }
  };

  // ---------------------------------------------------------------- Gửi

  const submit = async () => {
    for (const s of [1, 2, 3] as Step[]) {
      const e = stepErrors(s);
      if (Object.keys(e).length > 0) {
        setErrors(e);
        setStep(s);
        return;
      }
    }
    if (captchaEnabled && !captcha && !editSeq) {
      setMessage({ text: "Đang xác minh chống spam, vui lòng đợi vài giây rồi bấm lại." });
      return;
    }

    setSubmitting(true);
    setMessage(null);
    setDuplicate(null);
    setErrors({});
    const body = {
      listing: {
        categorySlug: fields.categorySlug,
        title: fields.title,
        description: fields.description,
        price: Number(fields.price || 0),
        isNegotiable: fields.isNegotiable,
        attributes: Object.fromEntries(Object.entries(fields.attributes).filter(([, v]) => (Array.isArray(v) ? v.length > 0 : v !== ""))),
        wardCode: fields.wardCode,
        youtubeUrl: fields.youtubeUrl.trim() || null,
        imageIds: photos.filter((p) => p.status === "done" && p.id).map((p) => p.id!),
        delivery: fields.delivery,
        shippingFee: ships(fields.delivery) ? fields.shippingFee || null : null,
      },
      acceptCommitment: commit,
      captchaToken: captcha,
    };

    try {
      dirty.current = false; // không để lượt tự lưu tạo lại nháp ngay sau khi đăng
      const result = editSeq
        ? await apiFetch<SubmitResult>(`/my/listings/${editSeq}`, { method: "PUT", body })
        : await apiFetch<SubmitResult>("/my/listings", { method: "POST", body });
      if (!editSeq) track({ name: "post_listing", seq: result.seq, status: result.status });
      router.push(result.status === "Active" ? listingPath(result) : `/tin-cua-toi?da-gui=${result.seq}`);
    } catch (e) {
      setSubmitting(false);
      setCaptchaReset((n) => n + 1);
      if (!(e instanceof ApiError)) {
        setMessage({ text: "Có lỗi xảy ra, vui lòng thử lại." });
        return;
      }
      const p = e.problem;
      if (p.errors) {
        const mapped = Object.fromEntries(Object.entries(p.errors).map(([k, v]) => [k, v[0]]));
        setErrors(mapped);
        setStep(Math.min(...Object.keys(mapped).map(STEP_OF_FIELD)) as Step);
        return;
      }
      if (p.code === "duplicate" && p.duplicate) {
        setDuplicate(p.duplicate as DuplicateInfo);
        return;
      }
      const toAccount = ["email_not_verified", "phone_not_verified", "consent_required"].includes(p.code ?? "");
      setMessage({ text: p.title, link: toAccount ? { href: "/tai-khoan", label: "Mở trang Tài khoản" } : undefined });
    }
  };

  // ---------------------------------------------------------------- Giao diện

  if (authStatus === "user" && me && !postingOpen && !me.adminRole) return <PostingClosedNote />;
  if (loadError) return <p className="form-message">{loadError}</p>;
  if (!ready || !me) return <p className="muted" style={{ margin: "48px 0" }}>Đang tải…</p>;

  const field = (key: string) => errors[key];

  return (
    <div className="sell">
      <div className="sell-head">
        <h1>{editSeq ? "Sửa tin" : "Đăng tin"}</h1>
        <p className="muted" aria-live="polite">
          {savedAt ? `Đã lưu nháp lúc ${savedAt.toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" })}` : "Tự lưu nháp mỗi 10 giây"}
        </p>
      </div>

      {editing?.status === "Rejected" && editing.statusReason && (
        <p className="form-message">Tin bị từ chối: {editing.statusReason}. Sửa lại rồi bấm Lưu để gửi duyệt lại.</p>
      )}
      {!me.emailVerified && !me.phoneVerified && (
        <div className="alert" role="note">
          <p>
            Bạn cần xác thực email trước khi đăng tin. Cứ soạn tin trước — nháp được lưu lại. <Link href="/tai-khoan">Gửi lại email xác thực</Link>
          </p>
        </div>
      )}
      {pendingDraft && (
        <div className="alert" role="note">
          <div style={{ display: "grid", gap: 10 }}>
            <p>{editSeq ? "Bạn có thay đổi chưa lưu cho tin này." : "Bạn có một tin đang soạn dở."} Tiếp tục bản nháp?</p>
            <div style={{ display: "flex", gap: 10, flexWrap: "wrap" }}>
              <button type="button" className="btn btn-primary" onClick={() => restoreDraft(pendingDraft)}>
                Tiếp tục nháp
              </button>
              <button type="button" className="btn btn-outline" onClick={() => void discardDraft()}>
                {editSeq ? "Bỏ thay đổi" : "Bắt đầu tin mới"}
              </button>
            </div>
          </div>
        </div>
      )}

      <ol className="steps" aria-label="Các bước">
        {(["Ảnh", "Thông tin", "Giá & khu vực"] as const).map((label, i) => (
          <li key={label} aria-current={step === i + 1 ? "step" : undefined}>
            <button type="button" onClick={() => setStep((i + 1) as Step)} disabled={i + 1 > step && Object.keys(stepErrors(step)).length > 0}>
              <span className="step-no">{i + 1}</span> {label}
            </button>
          </li>
        ))}
      </ol>

      {message && (
        <p className="form-message" role="alert">
          {message.text} {message.link && <Link href={message.link.href}>{message.link.label}</Link>}
        </p>
      )}
      {duplicate && <DuplicateBox duplicate={duplicate} />}

      {step === 1 && (
        <section className="sell-card" aria-label="Ảnh">
          <h2>Ảnh sản phẩm</h2>
          <p className="muted">
            1–{MAX_IMAGES} ảnh, mỗi ảnh tối đa 10 MB. Ảnh đầu tiên là ảnh bìa. Ảnh thật, đủ sáng, chụp cả chỗ lỗi (nếu có) giúp bán nhanh hơn.
          </p>
          <div
            className="photo-grid"
            onDragOver={(e) => e.preventDefault()}
            onDrop={(e: DragEvent) => {
              e.preventDefault();
              if (e.dataTransfer.files.length > 0) addFiles(e.dataTransfer.files);
            }}
          >
            {photos.map((p, i) => (
              <figure
                key={p.key}
                className={`photo-tile${p.status === "error" ? " is-error" : ""}`}
                draggable={p.status === "done"}
                onDragStart={() => (dragFrom.current = i)}
                onDrop={(e) => {
                  if (dragFrom.current !== null && e.dataTransfer.files.length === 0) {
                    e.preventDefault();
                    e.stopPropagation();
                    movePhoto(dragFrom.current, i);
                    dragFrom.current = null;
                  }
                }}
              >
                {/* eslint-disable-next-line @next/next/no-img-element -- ảnh xem trước (blob:) hoặc ảnh đã resize sẵn */}
                <img src={p.preview} alt={`Ảnh ${i + 1}`} />
                {i === 0 && p.status === "done" && <span className="photo-cover">Ảnh bìa</span>}
                {p.status === "uploading" && (
                  <span className="photo-progress" role="status">
                    Đang tải {p.progress}%
                  </span>
                )}
                {p.status === "error" && (
                  <span className="photo-error" role="alert">
                    {p.error}
                    {p.file && (
                      <button type="button" onClick={() => void uploadPhoto(p)}>
                        Thử lại
                      </button>
                    )}
                  </span>
                )}
                <figcaption>
                  <button type="button" aria-label="Chuyển sang trái" onClick={() => movePhoto(i, i - 1)} disabled={i === 0}>
                    ‹
                  </button>
                  {i > 0 && p.status === "done" && (
                    <button type="button" onClick={() => movePhoto(i, 0)}>
                      Làm bìa
                    </button>
                  )}
                  <button type="button" aria-label="Chuyển sang phải" onClick={() => movePhoto(i, i + 1)} disabled={i === photos.length - 1}>
                    ›
                  </button>
                  <button type="button" aria-label="Xoá ảnh" onClick={() => removePhoto(p.key)}>
                    ✕
                  </button>
                </figcaption>
              </figure>
            ))}
            {photos.length < MAX_IMAGES && (
              <div className="photo-add">
                <label className="btn btn-primary only-mobile">
                  Chụp ảnh
                  <input type="file" accept="image/*" capture="environment" onChange={onPick} hidden />
                </label>
                <label className="btn btn-outline">
                  Chọn ảnh
                  <input type="file" accept="image/*,.heic,.heif" multiple onChange={onPick} hidden />
                </label>
                <span className="muted hide-mobile">hoặc kéo thả ảnh vào đây</span>
              </div>
            )}
          </div>
          {field("imageIds") && <p className="field-error">{field("imageIds")}</p>}
        </section>
      )}

      {step === 2 && (
        <section className="sell-card" aria-label="Thông tin">
          <h2>Thông tin sản phẩm</h2>
          <div className="form-stack">
            <div className="form-row">
              <span className="label">Danh mục</span>
              <div className="option-chips">
                {tree.map((c) => (
                  <button key={c.slug} type="button" className={`chip${fields.rootSlug === c.slug ? " is-active" : ""}`} onClick={() => chooseRoot(c)}>
                    {c.name}
                  </button>
                ))}
              </div>
              {root && root.children.length > 0 && (
                <div className="option-chips" style={{ marginTop: 8 }}>
                  {root.children.map((c) => (
                    <button
                      key={c.slug}
                      type="button"
                      className={`chip${fields.categorySlug === c.slug ? " is-active" : ""}`}
                      onClick={() => update({ categorySlug: c.slug })}
                    >
                      {c.name}
                    </button>
                  ))}
                </div>
              )}
              {field("categorySlug") && <p className="field-error">{field("categorySlug")}</p>}
            </div>

            <div className="form-row">
              <label htmlFor="title">Tiêu đề</label>
              <input
                id="title"
                className="field"
                maxLength={120}
                value={fields.title}
                placeholder="VD: Đầm lụa xanh dự tiệc, mặc 1 lần"
                onChange={(e) => update({ title: e.target.value })}
                aria-invalid={field("title") ? true : undefined}
              />
              <p className="hint">{fields.title.length}/120</p>
              {field("title") && <p className="field-error">{field("title")}</p>}
            </div>

            {attributes.length > 0 && (
              <AttributeFields
                attributes={attributes}
                values={fields.attributes}
                errors={errors}
                onChange={(code, value) => update({ attributes: { ...fields.attributes, [code]: value } })}
              />
            )}

            <div className="form-row">
              <label htmlFor="description">Mô tả</label>
              <textarea
                id="description"
                className="field"
                rows={6}
                maxLength={5000}
                value={fields.description}
                placeholder="Tình trạng, số lần mặc, chất vải, lỗi (nếu có), lý do pass…"
                onChange={(e) => update({ description: e.target.value })}
                aria-invalid={field("description") ? true : undefined}
              />
              <p className="hint">Chữ thuần, không cần ghi số điện thoại (người mua bấm Gọi/Zalo trên tin). {fields.description.length}/5000</p>
              {field("description") && <p className="field-error">{field("description")}</p>}
            </div>
          </div>
        </section>
      )}

      {step === 3 && (
        <section className="sell-card" aria-label="Giá và khu vực">
          <h2>Giá & khu vực</h2>
          <div className="form-stack">
            <div className="form-row">
              <label htmlFor="price">Giá bán (đ)</label>
              <input
                id="price"
                className="field"
                inputMode="numeric"
                value={fields.price ? Number(fields.price).toLocaleString("vi-VN") : ""}
                placeholder="VD: 250.000"
                onChange={(e) => update({ price: e.target.value.replace(/\D/g, "").slice(0, 10) })}
                aria-invalid={field("price") ? true : undefined}
              />
              {fields.price && <p className="hint">{formatPrice(Number(fields.price))}</p>}
              <label className="check">
                <input type="checkbox" checked={fields.isNegotiable} onChange={(e) => update({ isNegotiable: e.target.checked })} />
                <span>Có thương lượng</span>
              </label>
              {field("price") && <p className="field-error">{field("price")}</p>}
            </div>

            <div className="form-row">
              <label htmlFor="province">Tỉnh/thành</label>
              <ProvinceCombobox
                key={`p-${fields.provinceCode ? "set" : "empty"}`}
                id="province"
                provinces={provinces}
                defaultValue={fields.provinceCode || undefined}
                emptyLabel="Chọn tỉnh/thành"
                onChange={(code) => update({ provinceCode: code ?? "", wardCode: "" })}
              />
            </div>
            <div className="form-row">
              <label htmlFor="ward">Phường/xã</label>
              <div className="select-wrap">
                <select
                  id="ward"
                  className="field"
                  value={fields.wardCode}
                  disabled={!fields.provinceCode}
                  onChange={(e) => update({ wardCode: e.target.value })}
                  aria-invalid={field("wardCode") ? true : undefined}
                >
                  <option value="">{fields.provinceCode ? "Chọn phường/xã" : "Chọn tỉnh/thành trước"}</option>
                  {provinceWards.map((w) => (
                    <option key={w.code} value={w.code}>
                      {w.name}
                    </option>
                  ))}
                </select>
              </div>
              <p className="hint">Tin chỉ hiện phường/xã, không bao giờ hiện địa chỉ cụ thể của bạn.</p>
              {field("wardCode") && <p className="field-error">{field("wardCode")}</p>}
            </div>

            <div className="form-row">
              <span className="label" id="delivery-label">
                Hình thức giao
              </span>
              <div className="option-chips" role="group" aria-labelledby="delivery-label">
                {DELIVERY_OPTIONS.map((o) => {
                  const on = fields.delivery.includes(o.value);
                  return (
                    <button
                      key={o.value}
                      type="button"
                      className={`chip${on ? " is-active" : ""}`}
                      aria-pressed={on}
                      onClick={() =>
                        update({ delivery: on ? fields.delivery.filter((v) => v !== o.value) : [...fields.delivery, o.value] })
                      }
                    >
                      {o.label}
                    </button>
                  );
                })}
              </div>
              <p className="hint">Chọn tất cả cách bạn nhận giao. Người mua lọc tin theo mục này.</p>
              {field("delivery") && <p className="field-error">{field("delivery")}</p>}
            </div>

            {ships(fields.delivery) && (
              <div className="form-row">
                <span className="label" id="fee-label">
                  Phí ship
                </span>
                <div className="option-chips" role="radiogroup" aria-labelledby="fee-label">
                  {SHIPPING_FEE_OPTIONS.map((o) => (
                    <button
                      key={o.value}
                      type="button"
                      role="radio"
                      aria-checked={fields.shippingFee === o.value}
                      className={`chip${fields.shippingFee === o.value ? " is-active" : ""}`}
                      onClick={() => update({ shippingFee: o.value })}
                    >
                      {o.label}
                    </button>
                  ))}
                </div>
                {field("shippingFee") && <p className="field-error">{field("shippingFee")}</p>}
              </div>
            )}

            <div className="form-row">
              <label htmlFor="youtube">Video YouTube (không bắt buộc)</label>
              <input
                id="youtube"
                className="field"
                type="url"
                inputMode="url"
                value={fields.youtubeUrl}
                placeholder="https://youtu.be/…"
                onChange={(e) => update({ youtubeUrl: e.target.value })}
              />
              {field("youtubeUrl") && <p className="field-error">{field("youtubeUrl")}</p>}
            </div>

            <details className="banned" open>
              <summary>Hàng không được đăng</summary>
              <ul>
                {BANNED.map((b) => (
                  <li key={b}>{b}</li>
                ))}
              </ul>
              <p className="hint">
                {postingOpen && (
                  <>
                    Xem đủ trong <Link href="/quy-che" target="_blank">Quy chế hoạt động</Link>.{" "}
                  </>
                )}
                Tin vi phạm bị gỡ, tài khoản có thể bị khoá.
              </p>
            </details>

            <div className="form-row">
              <label className="check">
                <input type="checkbox" checked={commit} onChange={(e) => setCommit(e.target.checked)} />
                <span>
                  Tôi cam kết thông tin trung thực, hàng hoá hợp pháp, có quyền sử dụng các hình ảnh này và tự chịu trách nhiệm về nội dung tin
                  đăng cũng như giao dịch.
                </span>
              </label>
              {field("acceptCommitment") && <p className="field-error">{field("acceptCommitment")}</p>}
            </div>

            {!editSeq && <TurnstileWidget onToken={setCaptcha} resetSignal={captchaReset} />}
          </div>
        </section>
      )}

      <div className="sell-actions">
        {step > 1 && (
          <button type="button" className="btn btn-outline" onClick={() => setStep((s) => (s - 1) as Step)}>
            ← Quay lại
          </button>
        )}
        {step < 3 ? (
          <button type="button" className="btn btn-primary" onClick={goNext}>
            Tiếp tục →
          </button>
        ) : (
          <button type="button" className="btn btn-primary" onClick={() => void submit()} disabled={submitting}>
            {submitting ? "Đang gửi…" : editSeq ? "Lưu thay đổi" : "Đăng tin"}
          </button>
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Thuộc tính theo danh mục

function AttributeFields({
  attributes,
  values,
  errors,
  onChange,
}: {
  attributes: AttributeDto[];
  values: Record<string, string | string[]>;
  errors: Record<string, string>;
  onChange: (code: string, value: string | string[]) => void;
}) {
  const main = attributes.filter((a) => a.group !== "measurements");
  const measurements = attributes.filter((a) => a.group === "measurements");
  return (
    <>
      {main.map((a) => (
        <AttributeField key={a.code} attribute={a} value={values[a.code]} error={errors[`attributes.${a.code}`]} onChange={(v) => onChange(a.code, v)} />
      ))}
      {measurements.length > 0 && (
        <div className="form-row">
          <span className="label">Số đo (không bắt buộc, giúp người mua chọn đúng size)</span>
          <div className="measure-grid">
            {measurements.map((a) => (
              <label key={a.code} className="measure">
                <span>{a.name}</span>
                <input
                  className="field"
                  inputMode="decimal"
                  value={(values[a.code] as string) ?? ""}
                  onChange={(e) => onChange(a.code, e.target.value.replace(/[^\d.,]/g, "").replace(",", "."))}
                />
                {a.unit && <span className="muted">{a.unit}</span>}
                {errors[`attributes.${a.code}`] && <span className="field-error">{errors[`attributes.${a.code}`]}</span>}
              </label>
            ))}
          </div>
        </div>
      )}
    </>
  );
}

function AttributeField({
  attribute: a,
  value,
  error,
  onChange,
}: {
  attribute: AttributeDto;
  value: string | string[] | undefined;
  error?: string;
  onChange: (value: string | string[]) => void;
}) {
  const id = `attr-${a.code}`;
  const label = `${a.name}${a.isRequired ? "" : " (không bắt buộc)"}`;
  let control;

  if (a.dataType === "MultiSelect") {
    const selected = Array.isArray(value) ? value : [];
    control = (
      <div className="option-chips" role="group" aria-label={a.name}>
        {a.options.map((o) => {
          const on = selected.includes(o.value);
          return (
            <button
              key={o.value}
              type="button"
              className={`chip${on ? " is-active" : ""}`}
              aria-pressed={on}
              onClick={() => onChange(on ? selected.filter((v) => v !== o.value) : selected.length < 5 ? [...selected, o.value] : selected)}
            >
              {o.label}
            </button>
          );
        })}
      </div>
    );
  } else if (a.dataType === "SingleSelect" && a.allowCustomValue) {
    // Thương hiệu: chọn trong danh sách hoặc gõ tên mới.
    const text = typeof value === "string" ? (a.options.find((o) => o.value === value)?.label ?? value) : "";
    control = (
      <>
        <input
          id={id}
          className="field"
          list={`${id}-list`}
          maxLength={60}
          value={text}
          onChange={(e) => onChange(a.options.find((o) => o.label.toLowerCase() === e.target.value.trim().toLowerCase())?.value ?? e.target.value)}
        />
        <datalist id={`${id}-list`}>
          {a.options.map((o) => (
            <option key={o.value} value={o.label} />
          ))}
        </datalist>
      </>
    );
  } else if (a.dataType === "SingleSelect" && a.options.length <= 16) {
    control = (
      <div className="option-chips" role="radiogroup" aria-label={a.name}>
        {a.options.map((o) => (
          <button
            key={o.value}
            type="button"
            role="radio"
            aria-checked={value === o.value}
            className={`chip${value === o.value ? " is-active" : ""}`}
            onClick={() => onChange(value === o.value ? "" : o.value)}
          >
            {o.label}
          </button>
        ))}
      </div>
    );
  } else if (a.dataType === "SingleSelect") {
    control = (
      <div className="select-wrap">
        <select id={id} className="field" value={(value as string) ?? ""} onChange={(e) => onChange(e.target.value)}>
          <option value="">Chọn {a.name.toLowerCase()}</option>
          {a.options.map((o) => (
            <option key={o.value} value={o.value}>
              {o.label}
            </option>
          ))}
        </select>
      </div>
    );
  } else {
    control = (
      <input
        id={id}
        className="field"
        inputMode={a.dataType === "Number" ? "decimal" : undefined}
        maxLength={a.dataType === "Number" ? 6 : 100}
        value={(value as string) ?? ""}
        onChange={(e) => onChange(e.target.value)}
      />
    );
  }

  return (
    <div className="form-row">
      {a.dataType === "SingleSelect" && !a.allowCustomValue && a.options.length <= 16 ? (
        <span className="label">{label}</span>
      ) : a.dataType === "MultiSelect" ? (
        <span className="label">{label} — chọn tối đa 5</span>
      ) : (
        <label htmlFor={id}>{label}</label>
      )}
      {control}
      {error && <p className="field-error">{error}</p>}
    </div>
  );
}

// ---------------------------------------------------------------- Tin trùng

function DuplicateBox({ duplicate }: { duplicate: DuplicateInfo }) {
  const [state, setState] = useState<"idle" | "busy" | "done" | string>("idle");
  const canBump = duplicate.status === "Active" && (!duplicate.nextBumpAt || new Date(duplicate.nextBumpAt) <= new Date());
  return (
    <div className="alert alert-strong" role="alert">
      <div style={{ display: "grid", gap: 10 }}>
        <p>
          Bạn đã có tin gần giống: <Link href={listingPath(duplicate)}>“{duplicate.title}”</Link>. Đăng trùng sẽ bị chặn — hãy làm mới tin cũ để
          đưa lên đầu danh sách.
        </p>
        {state === "done" ? (
          <p>Đã làm mới tin cũ.</p>
        ) : state !== "idle" && state !== "busy" ? (
          <p>{state}</p>
        ) : null}
        <div style={{ display: "flex", gap: 10, flexWrap: "wrap" }}>
          {canBump && state !== "done" && (
            <button
              type="button"
              className="btn btn-primary"
              disabled={state === "busy"}
              onClick={async () => {
                setState("busy");
                try {
                  await apiFetch(`/my/listings/${duplicate.seq}/bump`, { method: "POST" });
                  track({ name: "bump_listing", seq: duplicate.seq });
                  setState("done");
                } catch (e) {
                  setState(e instanceof ApiError ? e.problem.title : "Không làm mới được, vui lòng thử lại.");
                }
              }}
            >
              Làm mới tin cũ
            </button>
          )}
          <Link href="/tin-cua-toi" className="btn btn-outline">
            Quản lý tin của tôi
          </Link>
        </div>
        {!canBump && duplicate.nextBumpAt && (
          <p className="hint">Tin cũ được làm mới lại lúc {new Date(duplicate.nextBumpAt).toLocaleString("vi-VN", { dateStyle: "short", timeStyle: "short" })}.</p>
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- Tiện ích

function donePhoto(img: UploadedImage): Photo {
  return { key: img.id, id: img.id, preview: img.thumbUrl, status: "done", progress: 100 };
}

function fromInput(listing: EditableListing, tree: CategoryTreeNode[]): Fields {
  const d = listing.data;
  const root = tree.find((c) => c.slug === d.categorySlug || c.children.some((ch) => ch.slug === d.categorySlug));
  const attributes: Record<string, string | string[]> = {};
  for (const [k, v] of Object.entries(d.attributes ?? {})) {
    if (Array.isArray(v)) attributes[k] = v.map(String);
    else if (v !== null && v !== undefined) attributes[k] = String(v);
  }
  return {
    rootSlug: root?.slug ?? "",
    categorySlug: d.categorySlug ?? "",
    title: d.title ?? "",
    description: d.description ?? "",
    attributes,
    price: d.price ? String(d.price) : "",
    isNegotiable: d.isNegotiable,
    provinceCode: listing.provinceCode,
    wardCode: d.wardCode ?? "",
    youtubeUrl: d.youtubeUrl ?? "",
    delivery: d.delivery ?? [],
    shippingFee: d.shippingFee ?? "",
  };
}

/** Đổi danh mục: giữ thuộc tính chung (tình trạng, thương hiệu, màu), bỏ size/số đo vì mỗi nhóm hàng khác nhau. */
function keepCommon(attributes: Record<string, string | string[]>): Record<string, string | string[]> {
  const common = ["condition", "brand", "color"];
  return Object.fromEntries(Object.entries(attributes).filter(([k]) => common.includes(k)));
}

/** Thu nhỏ + chuyển JPEG trên máy người dùng. Trình duyệt không đọc được (vd HEIC trên Chrome) thì gửi file gốc để server xử lý. */
async function shrink(file: File): Promise<Blob> {
  try {
    const bitmap = await createImageBitmap(file);
    const scale = Math.min(1, MAX_UPLOAD_EDGE / Math.max(bitmap.width, bitmap.height));
    if (scale === 1 && file.type === "image/jpeg" && file.size < 1_500_000) {
      bitmap.close();
      return file;
    }
    const canvas = document.createElement("canvas");
    canvas.width = Math.round(bitmap.width * scale);
    canvas.height = Math.round(bitmap.height * scale);
    canvas.getContext("2d")?.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    bitmap.close();
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, "image/jpeg", 0.88));
    return blob && blob.size < file.size ? blob : file;
  } catch {
    return file;
  }
}
