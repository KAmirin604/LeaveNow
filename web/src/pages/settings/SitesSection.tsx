import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ErrorText } from '@/components/form'
import { primaryButton, secondaryButton } from '@/components/styles'
import { getSites, openLoginWindow, resumeSite, setDryRun } from '@/lib/endpoints'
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
    <section aria-labelledby="sites-heading" className="space-y-5">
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
  const dryRun = useMutation({
    mutationFn: (dryRunOnly: boolean) => setDryRun(site.site, dryRunOnly),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['sites'] }),
  })

  return (
    <li aria-label={site.displayName} className="space-y-3 py-5 text-sm last:pb-0">
      <div className="flex flex-wrap items-center gap-3">
        <span className="font-medium">{site.displayName}</span>
        <span className={site.isPaused ? 'rounded-md bg-amber-50 px-2 text-amber-800' : 'rounded-md bg-emerald-50 px-2 text-emerald-800'}>{statusText(site)}</span>
        <span className="flex flex-wrap gap-2 sm:ml-auto">
          <button
            type="button"
            className={`${secondaryButton} settings-action`}
            disabled={login.isPending}
            onClick={() => login.mutate(site.site)}
          >
            Open login window
          </button>
          {site.isPaused && (
            <button
              type="button"
              className={`${primaryButton} settings-action`}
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
      <label className="flex items-center gap-2">
        <input
          type="checkbox"
          checked={site.dryRunOnly}
          disabled={dryRun.isPending}
          onChange={(e) => dryRun.mutate(e.target.checked)}
        />
        Dry run only: fill forms but stop before Submit
      </label>
      {site.latestDryRuns.length > 0 && (
        <div>
          <p className="text-slate-600">Latest dry runs. Check every field before turning dry run off.</p>
          <ul className="mt-1 flex flex-wrap gap-3">
            {site.latestDryRuns.map((shot) => (
              <li key={shot.attemptId}>
                <a href={shot.screenshotUrl} target="_blank" rel="noreferrer" className="block text-xs text-blue-700 hover:underline">
                  <img
                    src={shot.screenshotUrl}
                    alt={`Dry run of ${shot.jobTitle} at ${shot.company}`}
                    className="h-28 rounded border border-slate-200"
                  />
                  {shot.jobTitle}, {shot.finishedAt ? formatDateTime(shot.finishedAt) : 'running'}
                </a>
              </li>
            ))}
          </ul>
        </div>
      )}
      {(login.isError || resume.isError || dryRun.isError) && (
        <ErrorText error={login.error ?? resume.error ?? dryRun.error} />
      )}
    </li>
  )
}

function statusText(site: SiteState) {
  if (!site.isPaused || !site.pauseReason) return 'Active'
  const until = site.pausedUntil ? `until ${formatDateTime(site.pausedUntil)}` : 'until you resume it'
  return `Paused: ${pauseText[site.pauseReason]}, ${until}`
}
