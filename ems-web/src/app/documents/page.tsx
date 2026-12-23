import { Suspense } from "react";
import { DocumentsAdminPage } from "@/features/documents/components/DocumentsAdminPage";
import { Spinner } from "@/shared/components/Spinner";

export default function DocumentsPage() {
  // B20: the page reads the compliance Fix link's filter with useSearchParams, so it needs a Suspense boundary.
  return (
    <main className="mx-auto max-w-6xl flex-1 px-4 py-10 sm:px-6">
      <Suspense
        fallback={
          <div className="flex justify-center py-16">
            <Spinner />
          </div>
        }
      >
        <DocumentsAdminPage />
      </Suspense>
    </main>
  );
}
