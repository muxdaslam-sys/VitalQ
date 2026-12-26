/**
 * SignalRService: Manages persistent WebSocket connection to the SignalR Hub (/hubs/queue)
 * and exposes reactive RxJS event streams for real-time queue synchronization.
 */

import { Injectable, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Subject, Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { QueueToken } from '../../shared/models/queue.model';

@Injectable({ providedIn: 'root' })
export class SignalRService {
  /** Underlying Microsoft SignalR connection instance */
  private hubConnection: signalR.HubConnection | null = null;

  // --------------------------------------------------------------------------
  // REACTIVE EVENT STREAMS (RxJS Subjects)
  // Components subscribe to these observables to update their Angular Signals.
  // --------------------------------------------------------------------------
  private tokenBookedSubject = new Subject<QueueToken>();
  private queueUpdatedSubject = new Subject<QueueToken>();
  private patientCalledSubject = new Subject<QueueToken>();
  private triageCompletedSubject = new Subject<QueueToken>();
  private scoresRecalculatedSubject = new Subject<string>();
  private doctorStatusChangedSubject = new Subject<{ doctorId: string; status: string }>();
  private sessionReplacedSubject = new Subject<{ sessionId: string }>();

  /** Emitted whenever any patient books a new token in a monitored department */
  public onTokenBooked$: Observable<QueueToken> = this.tokenBookedSubject.asObservable();

  /** Emitted whenever triage vitals are recorded, a patient is skipped, or queue moves */
  public onQueueUpdated$: Observable<QueueToken> = this.queueUpdatedSubject.asObservable();

  /** Emitted whenever a doctor presses "Call Next" in their consultation room */
  public onPatientCalled$: Observable<QueueToken> = this.patientCalledSubject.asObservable();

  /** Emitted whenever triage vitals are completed for a token */
  public onTriageCompleted$: Observable<QueueToken> = this.triageCompletedSubject.asObservable();

  /** Emitted by the backend AgingWorker background service (every 60s) */
  public onScoresRecalculated$: Observable<string> = this.scoresRecalculatedSubject.asObservable();

  /** Emitted whenever a physician's duty status (Available, Busy, OnLeave) is updated */
  public onDoctorStatusChanged$: Observable<{ doctorId: string; status: string }> = this.doctorStatusChangedSubject.asObservable();

  /** Emitted when this user signs in on another device, replacing the current session */
  public onSessionReplaced$: Observable<{ sessionId: string }> = this.sessionReplacedSubject.asObservable();

  /** Boolean flag tracking live WebSocket connection health */
  public isConnected = false;

  /** Reactive live WebSocket connection state for global status banners */
  public connectionState = signal<'connected' | 'reconnecting' | 'disconnected'>('disconnected');

  /** Tracks active broadcast groups to re-join after network reconnect */
  private activeDoctorGroupId: string | null = null;
  private isNurseStationGroupActive = false;
  private isAdminGroupActive = false;
  private activeTokenGroupIds = new Set<string>();
  private activeDoctorPublicGroupIds = new Set<string>();
  private activeUserGroupId: string | null = null;
  private startPromise: Promise<void> | null = null;
  private connectedToken: string | null = null;

  private getCurrentToken(): string {
    return sessionStorage.getItem('vq_token') || localStorage.getItem('vq_token') || '';
  }

  /**
   * Initializes and starts the persistent WebSocket connection to the SignalR Hub.
   * Deduplicates concurrent callers and reconnects cleanly if the auth token changes
   * (e.g. navigating from anonymous /track to authenticated /doctor).
   */
  startConnection(): Promise<void> {
    const currentToken = this.getCurrentToken();

    // Reuse existing socket only if it was opened with the exact same token state
    if (this.hubConnection && this.connectedToken === currentToken) {
      if (this.hubConnection.state === signalR.HubConnectionState.Connected) {
        return Promise.resolve();
      }
      if (this.startPromise) {
        return this.startPromise;
      }
    }

    const oldConnection = this.hubConnection;
    const stopOld = oldConnection && oldConnection.state !== signalR.HubConnectionState.Disconnected
      ? oldConnection.stop().catch(() => {})
      : Promise.resolve();

    this.connectedToken = currentToken;
    this.isConnected = false;

    this.startPromise = stopOld.then(() => {
      // DYNAMIC ACCESS TOKEN FACTORY (HIGH-RESILIENCY):
      // Evaluating `getCurrentToken()` inside the callback lambda ensures reconnects
      // after Wi-Fi drops transmit the freshly rotated JWT instead of a stale token.
      this.hubConnection = new signalR.HubConnectionBuilder()
        .withUrl(environment.signalrUrl, {
          accessTokenFactory: () => this.getCurrentToken()
        })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
        .configureLogging(signalR.LogLevel.Warning)
        .build();

      // Track live connection interruptions so the global banner can warn users immediately
      this.hubConnection.onreconnecting(() => {
        this.isConnected = false;
        this.connectionState.set('reconnecting');
      });

      this.hubConnection.onclose(() => {
        this.isConnected = false;
        this.connectionState.set('disconnected');
      });

      // Automatically re-join active broadcast groups upon reconnection
      this.hubConnection.onreconnected(async () => {
        this.isConnected = true;
        this.connectionState.set('connected');
        if (this.activeDoctorGroupId) {
          await this.joinDoctorGroup(this.activeDoctorGroupId);
        }
        if (this.isNurseStationGroupActive) {
          await this.joinNurseStationGroup();
        }
        if (this.isAdminGroupActive) {
          await this.joinAdminGroup();
        }
        for (const tokenId of this.activeTokenGroupIds) {
          await this.joinTokenGroup(tokenId);
        }
        for (const doctorId of this.activeDoctorPublicGroupIds) {
          await this.joinDoctorPublicGroup(doctorId);
        }
        if (this.activeUserGroupId) {
          await this.joinUserGroup(this.activeUserGroupId);
        }
      });

      this.registerServerEvents();

      return this.hubConnection
        .start()
        .then(() => {
          this.isConnected = true;
          this.connectionState.set('connected');
        })
        .catch((err) => {
          this.isConnected = false;
          this.connectionState.set('disconnected');
          console.warn('SignalR Connection Error:', err);
        });
    }).finally(() => {
      this.startPromise = null;
    });

    return this.startPromise;
  }

  /**
   * Cleanly closes the WebSocket connection during user logout or teardown.
   */
  stopConnection(): Promise<void> {
    this.activeDoctorGroupId = null;
    this.isNurseStationGroupActive = false;
    this.isAdminGroupActive = false;
    this.activeTokenGroupIds.clear();
    this.activeDoctorPublicGroupIds.clear();
    this.activeUserGroupId = null;
    this.connectedToken = null;
    this.startPromise = null;
    if (this.hubConnection) {
      return this.hubConnection.stop().then(() => {
        this.isConnected = false;
        this.connectionState.set('disconnected');
      });
    }
    return Promise.resolve();
  }

  // --------------------------------------------------------------------------
  // ROOM & GROUP TARGETING
  // Subscribes a client socket to targeted broadcast groups.
  // --------------------------------------------------------------------------

  /** Joins real-time updates for a specific doctor's room queue */
  async joinDoctorGroup(doctorId: string): Promise<void> {
    this.activeDoctorGroupId = doctorId.toLowerCase();
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinDoctorGroup', this.activeDoctorGroupId);
    }
  }

  /** Leaves a doctor's room queue broadcast */
  async leaveDoctorGroup(doctorId: string): Promise<void> {
    this.activeDoctorGroupId = null;
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveDoctorGroup', doctorId.toLowerCase());
    }
  }

  /** Joins privacy-safe queue-movement pings for a doctor (no patient names/phones) */
  async joinDoctorPublicGroup(doctorId: string): Promise<void> {
    const cleanId = doctorId.toLowerCase();
    this.activeDoctorPublicGroupIds.add(cleanId);
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinDoctorPublicGroup', cleanId);
    }
  }

  /** Leaves privacy-safe queue-movement pings for a doctor */
  async leaveDoctorPublicGroup(doctorId: string): Promise<void> {
    const cleanId = doctorId.toLowerCase();
    this.activeDoctorPublicGroupIds.delete(cleanId);
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveDoctorPublicGroup', cleanId);
    }
  }

  /** Joins real-time updates for the nurse triage desk station */
  async joinNurseStationGroup(): Promise<void> {
    this.isNurseStationGroupActive = true;
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinNurseStationGroup');
    }
  }

  /** Leaves the nurse triage desk broadcast group */
  async leaveNurseStationGroup(): Promise<void> {
    this.isNurseStationGroupActive = false;
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveNurseStationGroup');
    }
  }

  /** Joins real-time hospital administration KPI overview group */
  async joinAdminGroup(): Promise<void> {
    this.isAdminGroupActive = true;
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinAdminGroup');
    }
  }

  /** Leaves the administration broadcast group */
  async leaveAdminGroup(): Promise<void> {
    this.isAdminGroupActive = false;
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveAdminGroup');
    }
  }

  /** Joins real-time updates for a specific clinical department (e.g. Cardiology OPD) */
  async joinDepartmentGroup(deptId: string): Promise<void> {
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinDepartmentGroup', deptId.toLowerCase());
    }
  }

  /** Leaves a department's broadcast group */
  async leaveDepartmentGroup(deptId: string): Promise<void> {
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveDepartmentGroup', deptId.toLowerCase());
    }
  }

  /** Subscribes a patient to targeted alerts for their specific consultation slip */
  async joinTokenGroup(tokenId: string): Promise<void> {
    const cleanId = tokenId.toLowerCase();
    this.activeTokenGroupIds.add(cleanId);
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinTokenGroup', cleanId);
    }
  }

  /** Unsubscribes from a specific token group upon completion or cancellation */
  async leaveTokenGroup(tokenId: string): Promise<void> {
    const cleanId = tokenId.toLowerCase();
    this.activeTokenGroupIds.delete(cleanId);
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveTokenGroup', cleanId);
    }
  }

  /** Subscribes this device to per-user session replacement alerts */
  async joinUserGroup(userId: string): Promise<void> {
    this.activeUserGroupId = userId.toLowerCase();
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('JoinUserGroup', this.activeUserGroupId);
    }
  }

  /** Unsubscribes from per-user session replacement alerts */
  async leaveUserGroup(userId: string): Promise<void> {
    this.activeUserGroupId = null;
    if (this.hubConnection?.state === signalR.HubConnectionState.Connected) {
      await this.hubConnection.invoke('LeaveUserGroup', userId.toLowerCase());
    }
  }

  /**
   * Registers hub method listeners pushing events into local RxJS subjects.
   */
  private registerServerEvents(): void {
    if (!this.hubConnection) return;

    this.hubConnection.on('TokenBooked', (token: QueueToken) => {
      this.tokenBookedSubject.next(token);
    });

    this.hubConnection.on('QueueUpdated', (token: QueueToken) => {
      this.queueUpdatedSubject.next(token);
    });

    this.hubConnection.on('PatientCalled', (token: QueueToken) => {
      this.patientCalledSubject.next(token);
    });

    this.hubConnection.on('TriageCompleted', (token: QueueToken) => {
      this.triageCompletedSubject.next(token);
    });

    this.hubConnection.on('QueueScoresRecalculated', (timestamp: string) => {
      this.scoresRecalculatedSubject.next(timestamp);
    });

    this.hubConnection.on('DoctorStatusChanged', (data: { doctorId: string; status: string }) => {
      this.doctorStatusChangedSubject.next(data);
    });

    this.hubConnection.on('SessionReplaced', (data: { sessionId: string }) => {
      this.sessionReplacedSubject.next(data);
    });
  }
}
