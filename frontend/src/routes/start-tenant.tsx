import { useRef } from 'react'
import type { RefObject } from 'react'
import { createFileRoute } from '@tanstack/react-router'

import type { InitiateUserAndTenantDto } from '@/api/generated/models/types/initiate-user-and-tenant-dto'

import { Button } from '@/components/ui/button'
import { buttonVariants } from '@/components/ui/button-variants'
import { Link } from '@/components/ui/link'
import { Skeleton } from '@/components/ui/skeleton'
import { useMembership } from '@/domain/membership/apis/get-membership'
import { useStartTenant } from '@/domain/membership/apis/start-tenant'
import { StartTenantForm } from '@/domain/membership/components/start-tenant-form'
import { PageHeading } from '@/components/page-heading'

export const Route = createFileRoute('/start-tenant')({
  component: StartTenantPage,
  staticData: { breadcrumb: 'Start a tenant' },
})

function StartTenantPage() {
  const headingRef = useRef<HTMLHeadingElement>(null)

  return (
    <div className="mx-auto w-full max-w-4xl px-4 py-8">
      <PageHeading ref={headingRef}>Start a tenant</PageHeading>
      <div className="mt-6">
        <StartTenantContent headingRef={headingRef} />
      </div>
    </div>
  )
}

interface StartTenantContentProps {
  headingRef: RefObject<HTMLHeadingElement | null>
}

function StartTenantContent({ headingRef }: StartTenantContentProps) {
  const membership = useMembership()
  const startTenant = useStartTenant()

  const handleStart = async (body: InitiateUserAndTenantDto) => {
    const started = await startTenant.mutateAsync(body)
    // The message of the start replaces the form, so the focus must not fall to the body.
    headingRef.current?.focus()

    return started
  }

  // Check this before 'loading': a start invalidates the membership, and the load must not replace the success message.
  if (startTenant.data) {
    return (
      <div className="flex flex-col items-start gap-4">
        <p className="min-w-0 wrap-anywhere">
          You started {startTenant.data.tenant.name}. You are its admin, and you can now add the other users.
        </p>
        <Link to="/" className={buttonVariants()}>Go to the home page</Link>
      </div>
    )
  }

  if (membership.status === 'loading') {
    return <Skeleton role="status" aria-label="Loading your account" className="h-64 max-w-lg" />
  }

  if (membership.status === 'error') {
    return (
      <div role="alert" className="flex flex-col items-start gap-3 rounded-lg border border-destructive/20 bg-destructive/10 p-4 text-destructive">
        <p>{membership.message}</p>
        {membership.retry && <Button variant="outline" isPending={membership.isRetrying} onPress={membership.retry}>Try Again</Button>}
      </div>
    )
  }

  if (membership.status === 'member') {
    return (
      <div className="flex flex-col items-start gap-4">
        <p className="text-muted-foreground">You are already a member of a tenant. A user belongs to one tenant only.</p>
        <Link to="/" className={buttonVariants({ variant: 'outline' })}>Go to the home page</Link>
      </div>
    )
  }

  return (
    <div className="flex flex-col gap-6">
      <p className="max-w-lg text-muted-foreground">
        You are not a member of a tenant yet. Start one to use the app. You become its admin, and you can then add the
        other users.
      </p>
      <StartTenantForm profile={membership.profile} onStart={handleStart} />
    </div>
  )
}
