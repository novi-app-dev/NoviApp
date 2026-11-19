import { useEffect, useRef, useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { fetchBlob, uploadFile } from "../api/client";
import { useToast } from "../components/Toast";
import { useWrite } from "./useCrud";
import { t } from "../i18n";

const MAX_BYTES = 1024 * 1024;

/** Driver photo: loaded with the token (an <img src> can't send it), replace / remove for supervisors. */
export function DriverPhoto({ driverId, hasPhoto, canWrite }: { driverId: number; hasPhoto: boolean; canWrite: boolean }) {
  const url = `/api/drivers/${driverId}/photo`;
  const qc = useQueryClient();
  const toast = useToast();
  const write = useWrite();
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const photo = useQuery({ queryKey: ["driver-photo", driverId, hasPhoto], queryFn: () => fetchBlob(url), enabled: hasPhoto, staleTime: Infinity });
  const [src, setSrc] = useState<string | null>(null);
  useEffect(() => {
    if (!hasPhoto || !photo.data) { setSrc(null); return; }
    const u = URL.createObjectURL(photo.data);
    setSrc(u);
    return () => URL.revokeObjectURL(u);
  }, [photo.data, hasPhoto]);

  async function pick(file: File | undefined) {
    if (!file) return;
    if (file.size > MAX_BYTES || !/^image\/(jpeg|png|webp)$/.test(file.type)) {
      toast(t("Photo must be a JPEG, PNG or WebP image of at most 1 MB"), "error");
      return;
    }
    setBusy(true);
    try {
      await uploadFile(url, file);
      toast(t("Photo saved"), "success");
      await qc.invalidateQueries();
    } catch (e) {
      toast((e as Error).message, "error");
    } finally {
      setBusy(false);
      if (input.current) input.current.value = "";
    }
  }

  return (
    <section className="sub">
      <div className="sub-head"><h3>{t("Photo")}</h3></div>
      <div className="driver-photo">
        <div className="driver-photo-box">
          {src ? <img src={src} alt={t("Photo")} /> : <span className="muted">{hasPhoto && photo.isLoading ? "…" : t("No photo")}</span>}
        </div>
        {canWrite && (
          <div className="driver-photo-actions">
            <input ref={input} type="file" accept="image/jpeg,image/png,image/webp" hidden onChange={e => pick(e.target.files?.[0])} />
            <button type="button" disabled={busy} onClick={() => input.current?.click()}>{hasPhoto ? t("Replace photo") : t("Upload photo")}</button>
            {hasPhoto && (
              <button type="button" className="danger" disabled={busy || write.busy}
                onClick={() => write.run(url, "DELETE", undefined, t("Photo removed")).catch(() => {})}>{t("Remove")}</button>
            )}
            <span className="muted small">{t("JPEG, PNG or WebP, at most 1 MB")}</span>
          </div>
        )}
      </div>
    </section>
  );
}
