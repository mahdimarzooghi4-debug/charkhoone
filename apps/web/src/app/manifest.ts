import type { MetadataRoute } from "next";

export default function manifest(): MetadataRoute.Manifest {
  return {
    id: "/",
    name: "چارخونه",
    short_name: "چارخونه",
    description: "پلتفرم یکپارچه خدمات مالی مسکن",
    lang: "fa",
    dir: "rtl",
    start_url: "/",
    scope: "/",
    display: "standalone",
    theme_color: "#0D3B36",
    background_color: "#FFFFFF",
    icons: [
      { src: "/pwa/charkhoone-192.png", sizes: "192x192", type: "image/png" },
      { src: "/pwa/charkhoone-512.png", sizes: "512x512", type: "image/png" },
    ],
  };
}
