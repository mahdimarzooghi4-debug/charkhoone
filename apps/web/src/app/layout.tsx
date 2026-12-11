import type { Metadata, Viewport } from "next";
import { Vazirmatn } from "next/font/google";
import "./globals.css";

const vazirmatn = Vazirmatn({
  subsets: ["arabic"],
  weight: ["400", "500", "600", "700"],
  display: "swap",
  variable: "--font-vazirmatn",
});

export const metadata: Metadata = {
  title: "چارخونه",
  description: "پلتفرم ملی چارخونه",
  appleWebApp: { capable: true, title: "چارخونه", statusBarStyle: "default" },
  // Next emits the unprefixed capability tag; retain the Safari fallback as well.
  other: { "apple-mobile-web-app-capable": "yes" },
  // Setting custom Apple icons also requires explicit browser tab icons.
  icons: {
    icon: [
      { url: "/pwa/charkhoone-192.png", sizes: "192x192", type: "image/png" },
      { url: "/icon.svg", sizes: "256x256", type: "image/svg+xml" },
    ],
    apple: { url: "/pwa/apple-touch-icon.png", sizes: "180x180", type: "image/png" },
  },
};

export const viewport: Viewport = {
  themeColor: "#0D3B36",
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="fa" dir="rtl" className={vazirmatn.variable}>
      <body>{children}</body>
    </html>
  );
}
