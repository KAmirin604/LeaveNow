import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ErrorText } from '@/components/form'
import { card, primaryButton, secondaryButton } from '@/components/styles'
import { getSites, openLoginWindow, resumeSite } from '@/lib/endpoints'
import { formatDateTime } from '@/lib/format'
import type { SitePauseReason, SiteState } from '@/lib/types'

const pauseText: Record<SitePauseReason, string> = {
  Captcha: 'CAPTCHA or unusual-activity check',
  LoggedOut: 'logged out',
  RepeatedFailures: 'pages kept failing (the site may have changed its layout)',
}

export function SitesSection() {
  const sites = useQuery({ queryKey: ['sites'], queryFn: getSites, refetchInterval: 10_000 })

  return (
    <section aria-labelledby="sites-heading" className={`${card} space-y-3`}>
      <div>
        <h2 id="sites-heading" className="font-semibold">
          Job sites
        </h2>
        <p className="text-sm text-slate-600">
          LeaveNow searches in its own Chrome window. To log in, click Open login window, sign in by hand in the
          window that opens, then close it. LeaveNow never sees or stores your password.
        </p>
      </div>
      {sites.isPending ? (
        <p>Loading…</p>
      ) : sites.isError ? (
        <ErrorText error={sites.error} />
      ) : (
        <ul className="divide-y divide-slate-200">
          {sites.data.map((site) => (
            <SiteRow key={site.site} site={site} />
          ))}
        </ul>
      )}
    </section>
  )
}

function SiteRow({ site }: { site: SiteState }) {
  const queryClient = useQueryClient()
  const login = useMutation({ mutationFn: openLoginWindow })
  const resume = useMutation({
    mutationFn: resumeSite,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['sites'] }),
  })

  return (
    <li aria-label={site.displayName} className="space-y-1 py-3 text-sm">
      <div className="flex flex-wrap items-center gap-3">
        <span className="font-medium">{site.displayName}</span>
        <span className={site.isPaused ? 'text-red-700' : 'text-green-700'}>{statusText(site)}</span>
        <span className="ml-auto flex gap-2">
          <button
            type="button"
            className={secondaryButton}
            disabled={login.isPending}
            onClick={() => login.mutate(site.site)}
          >
            Open login window
          </button>
          {site.isPaused && (
            <button
              type="button"
              className={primaryButton}
              disabled={resume.isPending}
              onClick={() => resume.mutate(site.site)}
            >
              Resume
            </button>
          )}
        </span>
      </div>
      <p className="text-slate-600">{site.lastScanAt ? `Last scan ${formatDateTime(site.lastScanAt)}` : 'Not scanned yet'}</p>
      {site.isPaused && site.pauseReason === 'LoggedOut' && (
        <p className="text-slate-600">Log in again with Open login window, then click Resume.</p>
      )}
      {site.consecutiveFailures > 0 && site.lastError && (
        <p className="text-slate-600">
          Failed {site.consecutiveFailures} time(s) in a row. Last error: {site.lastError}
        </p>
      )}
      {login.isSuccess && (
        <p role="status" className="text-green-700">
          Opening the login window on this PC. Close it when you have logged in.
        </p>
      )}
      {(login.isError || resume.isError) && <ErrorText error={login.error ?? resume.error} />}
    </li>
  )
}

function statusText(site: SiteState) {
  if (!site.isPaused || !site.pauseReason) return 'Active'
  const until = site.pausedUntil ? `until ${formatDateTime(site.pausedUntil)}` : 'until you resume it'
  return `Paused: ${pauseText[site.pauseReason]}, ${until}`
}
