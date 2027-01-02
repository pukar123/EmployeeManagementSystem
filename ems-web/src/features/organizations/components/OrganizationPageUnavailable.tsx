import Link from "next/link";

type Props = {
  heading: string;
  text: string;
};

/** Shown in place of an admin-only organisation form: no fields, no submit button, just a way back home. */
export function OrganizationPageUnavailable({ heading, text }: Props) {
  return (
    <main className="mx-auto max-w-2xl flex-1 px-4 py-12 sm:px-6">
      <div className="rounded-xl border border-border bg-card p-6 shadow-sm dark:bg-card">
        <h1 className="text-2xl font-semibold text-foreground">{heading}</h1>
        <p className="mt-2 text-sm text-muted-foreground">{text}</p>
        <p className="mt-6">
          <Link href="/" className="text-sm font-medium text-primary hover:underline">
            Back to Home
          </Link>
        </p>
      </div>
    </main>
  );
}
