import type { Metadata, Viewport } from "next";
import localFont from "next/font/local";
import "./globals.css";

const vazirmatn = localFont({
  src: "./fonts/Vazirmatn.woff2",
  weight: "100 900",
  style: "normal",
  preload: true,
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
      { url: "/favicon.ico?v=1", sizes: "16x16 32x32 48x48 64x64", type: "image/x-icon" },
      { url: "/icon.svg?v=1", sizes: "256x256", type: "image/svg+xml" },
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
