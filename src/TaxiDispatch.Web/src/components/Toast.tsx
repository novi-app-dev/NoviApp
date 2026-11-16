import { createContext, useCallback, useContext, useState, type ReactNode } from "react";

type Kind = "info" | "success" | "warning" | "error";
interface Item { id: number; text: string; kind: Kind }

const ToastContext = createContext<(text: string, kind?: Kind) => void>(() => {});

export const useToast = () => useContext(ToastContext);

/** Short messages in the bottom corner; errors stay 8 s, others 4 s. Click to dismiss. */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<Item[]>([]);
  const push = useCallback((text: string, kind: Kind = "info") => {
    const id = Date.now() + Math.random();
    setItems(list => [...list.slice(-3), { id, text, kind }]);
    setTimeout(() => setItems(list => list.filter(i => i.id !== id)), kind === "error" || kind === "warning" ? 8000 : 4000);
  }, []);
  return (
    <ToastContext.Provider value={push}>
      {children}
      <div className="toasts" role="status" aria-live="polite">
        {items.map(i => (
          <div key={i.id} className={`toast ${i.kind}`} onClick={() => setItems(list => list.filter(x => x.id !== i.id))}>
            {i.text}
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}
