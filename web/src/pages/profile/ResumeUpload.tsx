import { useMutation } from '@tanstack/react-query'
import { ErrorText } from '@/components/form'
import { card } from '@/components/styles'
import { uploadResume } from '@/lib/endpoints'
import type { ProfileResponse } from '@/lib/types'

export function ResumeUpload({
  hasProfile,
  onUploaded,
}: {
  hasProfile: boolean
  onUploaded: (profile: ProfileResponse) => void
}) {
  const upload = useMutation({ mutationKey: ['profile', 'upload'], mutationFn: uploadResume, onSuccess: onUploaded })

  return (
    <section className={card}>
      <h2 className="font-semibold">{hasProfile ? 'Add from a resume' : 'Upload your resume'}</h2>
      <p className="text-sm text-slate-600">
        PDF up to 5 MB. Claude reads it into the profile below, copying your facts exactly.
        {hasProfile && ' It only adds what your profile lacks and never changes or removes what you have.'}
      </p>
      <input
        type="file"
        accept="application/pdf,.pdf"
        disabled={upload.isPending}
        className="mt-3 block max-w-full rounded-md text-sm text-slate-600
          file:mr-3 file:cursor-pointer file:rounded-md file:bg-slate-900 file:px-4 file:py-2
          file:font-semibold file:text-white enabled:hover:file:bg-slate-700
          focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-slate-900
          disabled:opacity-50 disabled:file:cursor-wait"
        onChange={(e) => {
          const file = e.target.files?.[0]
          e.target.value = ''
          if (!file) return
          upload.mutate(file)
        }}
      />
      {upload.isPending && <p className="mt-2 text-sm">Reading your resume. This takes about 20–40 seconds…</p>}
      {upload.isError && <ErrorText error={upload.error} />}
    </section>
  )
}
