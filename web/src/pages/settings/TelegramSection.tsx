import { useQuery } from '@tanstack/react-query'
import { ErrorText } from '@/components/form'
import { card } from '@/components/styles'
import { getTelegram } from '@/lib/endpoints'
import type { TelegramStatus } from '@/lib/types'

const code = 'rounded bg-slate-100 px-1 font-mono text-xs'

export function TelegramSection() {
  const telegram = useQuery({ queryKey: ['telegram'], queryFn: getTelegram })

  return (
    <section aria-labelledby="telegram-heading" className={`${card} space-y-2 text-sm`}>
      <h2 id="telegram-heading" className="font-semibold">
        Telegram
      </h2>
      {telegram.isPending ? (
        <p>Loading…</p>
      ) : telegram.isError ? (
        <ErrorText error={telegram.error} />
      ) : (
        <TelegramState status={telegram.data} />
      )}
    </section>
  )
}

function TelegramState({ status }: { status: TelegramStatus }) {
  const bot = status.botName ? `@${status.botName}` : 'your bot'

  if (status.setup === 'NotSetUp') {
    return (
      <>
        <p className="font-medium text-amber-700">Telegram not set up</p>
        <p className="text-slate-600">
          LeaveNow can send good jobs to your phone so you can answer GO, NO GO or Later there. Create a bot with
          @BotFather, set its token with <code className={code}>dotnet user-secrets set "Telegram:BotToken" "…"</code>{' '}
          and restart LeaveNow. The README has the steps.
        </p>
      </>
    )
  }

  if (status.setup === 'WaitingForStart') {
    return (
      <>
        <p className="font-medium text-amber-700">Waiting for /start</p>
        <p className="text-slate-600">
          Send <code className={code}>/start</code> to {bot} on Telegram. It replies with your chat ID: set it with{' '}
          <code className={code}>dotnet user-secrets set "Telegram:ChatId" "…"</code> and restart LeaveNow.
        </p>
      </>
    )
  }

  return (
    <>
      <p className="font-medium text-green-700">Connected to {bot}</p>
      <p className="text-slate-600">
        Good jobs arrive there with GO, NO GO and Later. If nothing arrives, check the chat ID: the bot ignores every
        other chat.
      </p>
    </>
  )
}
