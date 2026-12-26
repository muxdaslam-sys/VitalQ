import { Component, OnInit, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { IdleTimeoutService } from './core/services/idle-timeout.service';
import { ConnectionStatusOverlayComponent } from './shared/components/connection-status-overlay/connection-status-overlay.component';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ConnectionStatusOverlayComponent],
  templateUrl: './app.component.html',
  styleUrl: './app.component.css'
})
export class AppComponent implements OnInit {
  title = 'vitalq-web';

  /** Injected workstation idle watchdog */
  private idleTimeout = inject(IdleTimeoutService);

  ngOnInit(): void {
    // Activate 15-minute clinical workstation auto-lock (HIPAA Section 164.312)
    this.idleTimeout.startWatching();
  }
}
