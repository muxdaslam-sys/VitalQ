import { Component, ChangeDetectionStrategy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ServerStatusService } from '../../../core/services/server-status.service';
import { SignalRService } from '../../../core/services/signalr.service';
import { AuthService } from '../../../core/services/auth.service';

@Component({
  selector: 'app-connection-status-overlay',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './connection-status-overlay.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ConnectionStatusOverlayComponent {
  readonly serverStatus = inject(ServerStatusService);
  readonly signalR = inject(SignalRService);
  readonly auth = inject(AuthService);

  signOut(): void {
    this.serverStatus.clearError();
    this.auth.logout().subscribe();
  }
}
