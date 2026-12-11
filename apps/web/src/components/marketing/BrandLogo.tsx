type BrandLogoProps = {
  className?: string;
  source?: "landing" | "hub" | "footer" | "login" | "download" | "download-phone";
};

const highResolutionWordmark = "/brand/dashboard-logo.png";

const sources = {
  landing: { src: highResolutionWordmark, width: 220, height: 95 },
  hub: { src: "/brand/landing-hub.png", width: 152, height: 66 },
  footer: { src: highResolutionWordmark, width: 175, height: 76 },
  login: { src: highResolutionWordmark, width: 220, height: 95 },
  download: { src: highResolutionWordmark, width: 220, height: 95 },
  "download-phone": { src: highResolutionWordmark, width: 124, height: 54 },
} as const;

export function BrandLogo({ className = "", source = "landing" }: BrandLogoProps) {
  const logo = sources[source];

  return (
    <img
      className={["ch-brand-logo", className].filter(Boolean).join(" ")}
      src={logo.src}
      alt="چارخونه"
      width={logo.width}
      height={logo.height}
      loading="eager"
    />
  );
}
