import { useMutation } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText, Select, TextInput } from '@/components/form'
import { card, primaryButton, secondaryButton } from '@/components/styles'
import { captureCurrentStep, openJobPageForCapture } from '@/lib/endpoints'
import type { JobSource } from '@/lib/types'

const sites: readonly JobSource[] = ['LinkedIn', 'JobStreet']

/** Development only: the endpoints behind it exist only when the API runs in Development. */
export function CaptureSection() {
  const [site, setSite] = useState<JobSource | null>('LinkedIn')
  const [url, setUrl] = useState('')
  const open = useMutation({ mutationFn: () => openJobPageForCapture(site ?? 'LinkedIn', url.trim()) })
  const capture = useMutation({ mutationFn: captureCurrentStep })

  return (
    <section aria-labelledby="capture-heading" className={`${card} space-y-3`}>
      <div>
        <h2 id="capture-heading" className="font-semibold">
          Capture an apply form
        </h2>
        <p className="text-sm text-slate-600">
          Opens a job's page in LeaveNow's Chrome. Click Apply there and fill each step by hand, pressing Capture this
          step at each one. Close the window without submitting. LeaveNow never clicks anything in the form.
        </p>
      </div>
      <div className="grid gap-3 sm:grid-cols-[10rem_1fr]">
        <Select label="Site" value={site} options={sites} onChange={setSite} emptyLabel="Choose a site" />
        <TextInput label="Job page address" value={url} onChange={setUrl} />
      </div>
      <div className="flex gap-2">
        <button
          type="button"
          className={secondaryButton}
          disabled={open.isPending || site === null || url.trim() === ''}
          onClick={() => open.mutate()}
        >
          Open job page
        </button>
        <button
          type="button"
          className={primaryButton}
          disabled={capture.isPending}
          onClick={() => capture.mutate()}
        >
          Capture this step
        </button>
      </div>
      {open.isSuccess && !capture.data && (
        <p role="status" className="text-sm text-green-700">
          Opening the job page on this PC.
        </p>
      )}
      {capture.isSuccess && (
        <p role="status" className="text-sm text-green-700">
          Saved {capture.data.file}. Check it for your name, email and phone before copying it anywhere.
        </p>
      )}
      {(open.isError || capture.isError) && <ErrorText error={capture.error ?? open.error} />}
    </section>
  )
}
