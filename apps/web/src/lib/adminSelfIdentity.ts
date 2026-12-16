// The existing self-activation endpoint binds only the signed caller's subject.
export function selfIdentityActivationEnabled(env: Readonly<Record<string, string | undefined>>) {
  return env.CHARKHOONE_ADMIN_SELF_IDENTITY_ACTIVATION_ENABLED === "true"
    && env.CHARKHOONE_ADMIN_PREVIEW_MODE?.trim().toLowerCase() !== "true"
    && env.CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED !== "true";
}
export function selfIdentityOrigin(configured: string | undefined, actual: string | null): URL | null {
  try {
    const url = new URL(configured ?? "");
    return url.protocol === "https:" && url.origin === configured && actual === url.origin ? url : null;
  } catch { return null; }
}
export function validSelfIdentityConfirmation(form: FormData) {
  return [...form.keys()].length === 1 && form.get("confirm") === "self";
}
