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
  const upload = useMutation({ mutationFn: uploadResume, onSuccess: onUploaded })

  return (
    <section className={card}>
      <h2 className="font-semibold">{hasProfile ? 'Replace from a new resume' : 'Upload your resume'}</h2>
      <p className="text-sm text-slate-600">
        PDF up to 5 MB. Claude reads it into the profile below, copying your facts exactly.
      </p>
      <input
        type="file"
        accept="application/pdf,.pdf"
        disabled={upload.isPending}
        className="mt-3 block text-sm"
        onChange={(e) => {
          const file = e.target.files?.[0]
          e.target.value = ''
          if (!file) return
          if (hasProfile && !window.confirm('Replace your profile with this resume? Your edits will be lost.')) return
          upload.mutate(file)
        }}
      />
      {upload.isPending && <p className="mt-2 text-sm">Reading your resume. This takes about 20–40 seconds…</p>}
      {upload.isError && <ErrorText error={upload.error} />}
    </section>
  )
}
