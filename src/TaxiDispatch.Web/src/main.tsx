import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import "leaflet/dist/leaflet.css";
import "./styles.css";
import { ApiError } from "./api/client";
import { currentLang, followOtherWindow, loadLanguage } from "./i18n";

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // a 401 already sends the user to the login form; other errors are retried once
      retry: (count, e) => !(e instanceof ApiError && e.status >= 400 && e.status < 500) && count < 1,
      refetchOnWindowFocus: true,
    },
  },
});

// the user's language first: modules build some labels when they load
await loadLanguage();
document.documentElement.lang = currentLang();
followOtherWindow();
const [{ App }, { ToastProvider }] = await Promise.all([import("./App"), import("./components/Toast")]);

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <App />
      </ToastProvider>
    </QueryClientProvider>
  </StrictMode>,
);
