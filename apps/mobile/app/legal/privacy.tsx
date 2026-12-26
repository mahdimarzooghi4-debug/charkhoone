import { useMobileAuth } from "@/auth/MobileAuthProvider";
import { LegalDocumentScreen } from "@/components/LegalDocumentScreen";

export default function PrivacyScreen() {
  const { status } = useMobileAuth();
  return <LegalDocumentScreen document="privacy" fallbackHref={status === "authenticated" ? "/(tenant)/home" : "/(auth)/login"} />;
}
