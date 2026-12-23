import { Suspense } from "react";
import { Spinner } from "@/shared/components/Spinner";
import { LeaveChangesAuditSection } from "@/features/compliance/components";

export default function LeaveChangesPage() {
  // The section reads the Fix link's filters with useSearchParams, so it needs a Suspense boundary (Next 16).
  return (
    <main className="mx-auto max-w-6xl flex-1 px-4 py-10 sm:px-6">
      <Suspense
        fallback={
          <div className="flex justify-center py-16">
            <Spinner />
          </div>
        }
      >
        <LeaveChangesAuditSection />
      </Suspense>
    </main>
  );
}
