export type TransactionState =
  | 'PreflightBlocked'
  | 'AwaitingUac'
  | 'Applying'
  | 'RestartRequired'
  | 'VerifyingAfterRestart'
  | 'Completed'
  | 'RecoveryRequired'
  | 'Restored';

export type DriveType = 'fixed' | 'removable' | 'network' | 'ramdisk' | 'unknown';

export interface TargetVolumeInput {
  fileSystem: string;
  driveType: DriveType;
  freeMiB: number;
  isLocked?: boolean;
  isReadOnly?: boolean;
  isOnline?: boolean;
}

export interface TargetValidationResult {
  allowed: boolean;
  reason: string | null;
}

export interface PagefileTarget {
  driveLetter: string;
  pagefilePath: string;
  initialSizeMiB: number;
  maximumSizeMiB: number;
}

export interface ExpansionPlan {
  transactionId: string;
  ownerSid: string;
  nonce: string;
  expiresAtUtc: string;
  target: PagefileTarget;
  expectedVhdxExpansionMiB?: number;
  expectedCommitLimitMiB: number;
  snapshotId: string;
}

export type ExecutionMode = 'DryRunOnly' | 'Applied';

export interface TransactionResult {
  transactionId: string;
  state: TransactionState;
  outcome: string;
  message: string;
  completedAtUtc: string;
  executionMode: ExecutionMode;
  windowsConfigurationApplied: boolean;
  windowsErrorCode?: string;
}
