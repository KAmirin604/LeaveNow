import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Fragment, useState } from 'react'
import { ErrorText } from '@/components/form'
import { card, primaryButton, secondaryButton } from '@/components/styles'
import { approveJob, getDiscovery, getJob, getJobs, resumeScans, resumeUrl, scanNow } from '@/lib/endpoints'
import { formatDateTime } from '@/lib/format'
import type {
  ApplyOutcome,
  AttemptItem,
  DiscoveryStatus,
  FullScoreDetail,
  JobListItem,
  JobStatus,
  ScoreBreakdown,
} from '@/lib/types'

// Scans run in the background on the API; polling shows new jobs as they arrive.
const refetchInterval = 10_000

const statusLabel: Partial<Record<JobStatus, string>> = {
  BelowThreshold: 'Below threshold',
  NeedsManual: 'Needs manual',
}

const labelOf = (status: JobStatus) => statusLabel[status] ?? status

const statusFilters: { value: JobStatus | ''; label: string }[] = [
  { value: '', label: 'All' },
  ...(
    [
      'Notified',
      'Approved',
      'Tailored',
      'Applying',
      'Applied',
      'NeedsManual',
      'Failed',
      'Declined',
      'Scored',
      'BelowThreshold',
      'Screened',
      'Rejected',
      'Discovered',
    ] as const
  ).map((value) => ({
    value,
    label: labelOf(value),
  })),
]

const statusStyle: Partial<Record<JobStatus, string>> = {
  Notified: 'bg-violet-100 text-violet-800',
  Approved: 'bg-emerald-100 text-emerald-800',
  Tailored: 'bg-teal-100 text-teal-800',
  Applying: 'bg-sky-100 text-sky-800',
  Applied: 'bg-emerald-200 text-emerald-900',
  NeedsManual: 'bg-orange-100 text-orange-800',
  Failed: 'bg-red-100 text-red-800',
  Declined: 'bg-slate-200 text-slate-700',
  Scored: 'bg-blue-100 text-blue-800',
  BelowThreshold: 'bg-slate-100 text-slate-700',
  Screened: 'bg-green-100 text-green-800',
  Rejected: 'bg-slate-200 text-slate-700',
  Discovered: 'bg-amber-100 text-amber-800',
}

type SortOrder = 'score' | 'newest'

// The API returns jobs newest first, and Array.sort is stable, so equal scores stay newest first.
const byScore = (a: JobListItem, b: JobListItem) => (b.score ?? -1) - (a.score ?? -1)

const breakdownParts: { key: keyof ScoreBreakdown; label: string }[] = [
  { key: 'skills', label: 'Skills' },
  { key: 'seniority', label: 'Seniority' },
  { key: 'domain', label: 'Domain' },
  { key: 'locationSalary', label: 'Location and salary' },
]

const cell = 'px-3 py-2'
const select = 'rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm'

export default function JobsPage() {
  const [status, setStatus] = useState<JobStatus | ''>('')
  const [sort, setSort] = useState<SortOrder>('score')
  const jobs = useQuery({ queryKey: ['jobs', status], queryFn: () => getJobs(status), refetchInterval })

  return (
    <div className="space-y-4">
      <ScanPanel />
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-lg font-semibold">Jobs</h1>
        <label className="ml-auto flex items-center gap-2 text-sm text-slate-700">
          Sort by
          <select value={sort} onChange={(e) => setSort(e.target.value as SortOrder)} className={select}>
            <option value="score">Score</option>
            <option value="newest">Newest</option>
          </select>
        </label>
        <label className="flex items-center gap-2 text-sm text-slate-700">
          Status
          <select value={status} onChange={(e) => setStatus(e.target.value as JobStatus | '')} className={select}>
            {statusFilters.map((filter) => (
              <option key={filter.label} value={filter.value}>
                {filter.label}
              </option>
            ))}
          </select>
        </label>
      </div>
      {jobs.isPending ? (
        <p>Loading…</p>
      ) : jobs.isError ? (
        <ErrorText error={jobs.error} />
      ) : jobs.data.length === 0 ? (
        <p className="text-sm text-slate-600">
          {status
            ? `No ${labelOf(status).toLowerCase()} jobs.`
            : 'No jobs yet. Add a saved search and log in to the sites in Settings, then click Scan now.'}
        </p>
      ) : (
        <JobTable jobs={sort === 'score' ? jobs.data.toSorted(byScore) : jobs.data} />
      )}
    </div>
  )
}

function ScanPanel() {
  const queryClient = useQueryClient()
  const discovery = useQuery({ queryKey: ['discovery'], queryFn: getDiscovery, refetchInterval })
  const scan = useMutation({
    mutationFn: scanNow,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['discovery'] }),
  })
  const resume = useMutation({
    mutationFn: resumeScans,
    onSuccess: (status) => queryClient.setQueryData(['discovery'], status),
  })

  return (
    <section aria-label="Scanning" className={`${card} flex flex-wrap items-center gap-3 text-sm`}>
      {discovery.isPending ? (
        <span>Loading…</span>
      ) : discovery.isError ? (
        <ErrorText error={discovery.error} />
      ) : (
        <span className="text-slate-700">{scanSummary(discovery.data)}</span>
      )}
      {discovery.data?.paused && (
        <button
          type="button"
          className={`${secondaryButton} ml-auto`}
          disabled={resume.isPending}
          onClick={() => resume.mutate()}
        >
          Resume
        </button>
      )}
      <button
        type="button"
        className={`${primaryButton} ${discovery.data?.paused ? '' : 'ml-auto'}`}
        disabled={scan.isPending}
        onClick={() => scan.mutate()}
      >
        Scan now
      </button>
      {scan.isSuccess && (
        <span role="status" className="w-full text-green-700">
          Scan queued. New jobs appear below as they're found.
        </span>
      )}
      {(scan.isError || resume.isError) && <ErrorText error={scan.error ?? resume.error} />}
    </section>
  )
}

function scanSummary({ autoScan, paused, nextScanAt, lastStartedAt, lastFinishedAt }: DiscoveryStatus) {
  const running =
    lastStartedAt !== null && (lastFinishedAt === null || Date.parse(lastStartedAt) > Date.parse(lastFinishedAt))
  const last = running
    ? 'Scanning now…'
    : lastFinishedAt
      ? `Last scan finished ${formatDateTime(lastFinishedAt)}.`
      : 'No scan yet.'
  const next = paused
    ? 'Automatic scans are paused.'
    : !autoScan
      ? 'Automatic scans are off.'
      : nextScanAt
        ? `Next automatic scan after ${formatDateTime(nextScanAt)}.`
        : 'First automatic scan within 15 minutes.'
  return `${last} ${next}`
}

function JobTable({ jobs }: { jobs: JobListItem[] }) {
  const [openId, setOpenId] = useState<number | null>(null)

  return (
    <div className="overflow-x-auto rounded-lg border border-slate-200 bg-white">
      <table className="w-full text-left text-sm">
        <thead className="bg-slate-100 text-slate-600">
          <tr>
            <th className={cell}>Score</th>
            <th className={cell}>Job</th>
            <th className={cell}>Location</th>
            <th className={cell}>Salary</th>
            <th className={cell}>Site</th>
            <th className={cell}>Status</th>
            <th className={cell}>Found</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-200">
          {jobs.map((job) => {
            const open = openId === job.id
            const detailsId = `score-details-${job.id}`
            return (
              <Fragment key={job.id}>
                <tr className="align-top">
                  <td className={cell}>
                    {job.score === null ? (
                      <span className="text-slate-500">–</span>
                    ) : (
                      <div className="flex items-center gap-2">
                        <span className="text-base font-semibold tabular-nums">{job.score}</span>
                        <button
                          type="button"
                          className={`${secondaryButton} px-2 py-0.5 text-xs`}
                          aria-expanded={open}
                          aria-controls={detailsId}
                          onClick={() => setOpenId(open ? null : job.id)}
                        >
                          {open ? 'Hide' : 'Why?'}
                        </button>
                      </div>
                    )}
                  </td>
                  <td className={cell}>
                    <a href={job.url} target="_blank" rel="noreferrer" className="font-medium hover:underline">
                      {job.title}
                    </a>
                    <div className="text-slate-600">{job.company}</div>
                    {job.applyLabel && <div className="text-xs text-slate-500">{job.applyLabel}</div>}
                  </td>
                  <td className={cell}>{job.location ?? ''}</td>
                  <td className={cell}>{job.salaryText ?? <span className="text-slate-500">Not shown</span>}</td>
                  <td className={cell}>{job.source}</td>
                  <td className={cell}>
                    <span
                      className={`rounded px-1.5 py-0.5 text-xs ${statusStyle[job.status] ?? 'bg-slate-100 text-slate-700'}`}
                    >
                      {labelOf(job.status)}
                    </span>
                    {job.rejectReason && <div className="mt-1 text-xs text-slate-600">{job.rejectReason}</div>}
                    <JobActions job={job} />
                  </td>
                  <td className={cell}>{formatDateTime(job.discoveredAt)}</td>
                </tr>
                {open && (
                  <tr id={detailsId}>
                    <td colSpan={7} className="bg-slate-50 px-3 py-3">
                      <ScoreDetails job={job} />
                    </td>
                  </tr>
                )}
              </Fragment>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}

const approvable: JobStatus[] = ['Notified', 'BelowThreshold']
const withResume: JobStatus[] = ['Tailored', 'Applying', 'Applied', 'NeedsManual', 'Failed']

const outcomeLabel: Record<ApplyOutcome, string> = {
  Applied: 'Applied',
  Failed: 'Failed',
  NeedsManual: 'Sent to you to apply yourself',
  NeedsAnswer: 'Stopped at a question',
  DryRun: 'Dry run: filled, not sent',
  Unconfirmed: 'Submitted, not confirmed: check the site',
  Cancelled: 'Interrupted',
}

/** What the user can do or read next for a job, under its status. */
function JobActions({ job }: { job: JobListItem }) {
  const queryClient = useQueryClient()
  const approve = useMutation({
    mutationFn: () => approveJob(job.id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jobs'] }),
  })

  return (
    <>
      {job.failReason && <div className="mt-1 max-w-xs text-xs text-red-800">{job.failReason}</div>}
      {withResume.includes(job.status) && (
        <a
          href={resumeUrl(job.id)}
          target="_blank"
          rel="noreferrer"
          className="mt-1 block text-xs text-blue-700 hover:underline"
        >
          Resume PDF
        </a>
      )}
      {approvable.includes(job.status) && (
        <button
          type="button"
          className={`${secondaryButton} mt-1 block px-2 py-0.5 text-xs`}
          disabled={approve.isPending}
          aria-label={`Approve ${job.title}`}
          onClick={() => approve.mutate()}
        >
          Approve
        </button>
      )}
      {approve.isError && <ErrorText error={approve.error} />}
    </>
  )
}

function ScoreDetails({ job }: { job: JobListItem }) {
  const detail = useQuery({ queryKey: ['job', job.id], queryFn: () => getJob(job.id) })

  if (detail.isPending) return <p>Loading…</p>
  if (detail.isError) return <ErrorText error={detail.error} />

  const { quickScore, fullScore, attempts } = detail.data
  if (!fullScore) {
    return (
      <div className="space-y-3">
        <p className="text-slate-700">
          {quickScore === null
            ? 'Not scored yet.'
            : `Quick score ${quickScore}: a clear misfit, so it wasn't given a full score.`}
        </p>
        <Attempts job={job} attempts={attempts} />
      </div>
    )
  }

  return (
    <div className="space-y-3">
      <FullScoreSection job={job} fullScore={fullScore} />
      <Attempts job={job} attempts={attempts} />
    </div>
  )
}

function Attempts({ job, attempts }: { job: JobListItem; attempts: AttemptItem[] }) {
  if (attempts.length === 0) return null

  return (
    <section aria-label={`Applications for ${job.title}`}>
      <h2 className="font-medium">Applications</h2>
      <ul className="mt-1 space-y-1">
        {attempts.map((attempt) => (
          <li key={attempt.id} className="flex flex-wrap gap-x-3">
            <span className="tabular-nums text-slate-600">{formatDateTime(attempt.startedAt)}</span>
            <span>{attempt.outcome ? outcomeLabel[attempt.outcome] : 'Running'}</span>
            {attempt.error && <span className="text-slate-600">{attempt.error}</span>}
            {attempt.screenshotUrl && (
              <a href={attempt.screenshotUrl} target="_blank" rel="noreferrer" className="text-blue-700 hover:underline">
                Screenshot
              </a>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}

function FullScoreSection({ job, fullScore }: { job: JobListItem; fullScore: FullScoreDetail }) {
  return (
    <section aria-label={`Score breakdown for ${job.title}`} className="grid gap-4 sm:grid-cols-3">
      <div>
        <h2 className="font-medium">Breakdown</h2>
        <dl className="mt-1 grid grid-cols-[auto_auto] justify-start gap-x-4 gap-y-0.5">
          {breakdownParts.map(({ key, label }) => (
            <Fragment key={key}>
              <dt className="text-slate-600">{label}</dt>
              <dd className="tabular-nums">{fullScore.breakdown[key]}</dd>
            </Fragment>
          ))}
        </dl>
      </div>
      <div>
        <h2 className="font-medium">Top matches</h2>
        <ul className="mt-1 list-disc pl-5">
          {fullScore.topMatches.map((match) => (
            <li key={match}>{match}</li>
          ))}
        </ul>
      </div>
      <div>
        <h2 className="font-medium">Missing skills</h2>
        {fullScore.missingSkills.length === 0 ? (
          <p className="mt-1 text-slate-600">None</p>
        ) : (
          <ul className="mt-1 list-disc pl-5">
            {fullScore.missingSkills.map((skill) => (
              <li key={skill}>{skill}</li>
            ))}
          </ul>
        )}
      </div>
    </section>
  )
}
