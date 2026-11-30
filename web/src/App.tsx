import { useQuery } from '@tanstack/react-query'
import { NavLink, Route, Routes } from 'react-router'
import { getJson, type Health } from '@/lib/api'
import JobsPage from '@/pages/JobsPage'
import ProfilePage from '@/pages/ProfilePage'
import SettingsPage from '@/pages/SettingsPage'

const navClass = ({ isActive }: { isActive: boolean }) =>
  `px-3 py-1.5 rounded-md text-sm ${isActive ? 'bg-slate-900 text-white' : 'text-slate-700 hover:bg-slate-200'}`

export default function App() {
  const health = useQuery({ queryKey: ['health'], queryFn: () => getJson<Health>('/api/health') })

  return (
    <div className="min-h-screen bg-slate-50 text-slate-900">
      <header className="border-b bg-white">
        <div className="mx-auto flex max-w-5xl items-center gap-4 px-4 py-3">
          <span className="font-semibold">LeaveNow</span>
          <nav className="flex gap-1">
            <NavLink to="/" end className={navClass}>Jobs</NavLink>
            <NavLink to="/profile" className={navClass}>Profile</NavLink>
            <NavLink to="/settings" className={navClass}>Settings</NavLink>
          </nav>
          <span className="ml-auto text-xs text-slate-500">
            API: {health.isPending ? '…' : health.isError ? 'offline' : health.data.status}
          </span>
        </div>
      </header>
      <main className="mx-auto max-w-5xl px-4 py-6">
        <Routes>
          <Route path="/" element={<JobsPage />} />
          <Route path="/profile" element={<ProfilePage />} />
          <Route path="/settings" element={<SettingsPage />} />
        </Routes>
      </main>
    </div>
  )
}
