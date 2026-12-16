import { Skeleton, SkeletonGroup } from '../../components/Skeleton'
import { DisabledComposer } from './DisabledComposer'
import './conversation.css'

const TEXT_WIDTHS = ['72%', '48%', '80%', '40%']

type Props = {
  label: string
  composerText?: string | null
}

export function ConversationSkeleton({ label, composerText = 'Connecting…' }: Props) {
  return (
    <div className="conversation">
      <div className="conversation__scroll">
        <SkeletonGroup label={label}>
          {TEXT_WIDTHS.map((width) => (
            <div key={width} className="message message--skeleton">
              <Skeleton width={36} height={36} />
              <div className="message__main">
                <Skeleton width={128} />
                <Skeleton width={width} />
              </div>
            </div>
          ))}
        </SkeletonGroup>
      </div>
      {composerText && <DisabledComposer text={composerText} />}
    </div>
  )
}

export function ConversationPageSkeleton({ label }: { label: string }) {
  return (
    <>
      <div className="main__header">
        <Skeleton width={160} height={16} />
      </div>
      <div className="main__body main__body--conversation">
        <ConversationSkeleton label={label} />
      </div>
    </>
  )
}
