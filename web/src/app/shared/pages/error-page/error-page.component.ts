import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { AuthService } from '../../../core/services/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo.component';

interface ErrorPageData {
  statusCode?: string;
  title?: string;
  message?: string;
  showTrackLink?: boolean;
}

@Component({
  selector: 'app-error-page',
  standalone: true,
  imports: [CommonModule, RouterLink, BrandLogoComponent],
  templateUrl: './error-page.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ErrorPageComponent {
  private route = inject(ActivatedRoute);
  private auth = inject(AuthService);

  private routeData = toSignal(this.route.data, {
    initialValue: this.route.snapshot.data as ErrorPageData
  });

  statusCode = computed(() => this.routeData()?.['statusCode'] || '404');
  title = computed(() => this.routeData()?.['title'] || 'Page Not Found');
  message = computed(
    () =>
      this.routeData()?.['message'] ||
      'The page or clinic link you entered does not exist or may have moved.'
  );
  showTrackLink = computed(() => this.routeData()?.['showTrackLink'] !== false);
  isForbidden = computed(() => this.statusCode() === '403');

  isAuthenticated = computed(() => this.auth.isAuthenticated());
  homeRoute = computed(() =>
    this.isAuthenticated()
      ? this.auth.getRoleDefaultRoute(this.auth.userRole() || '')
      : '/login'
  );
  homeLabel = computed(() =>
    this.isAuthenticated() ? 'Return to My Portal' : 'Go to Sign In'
  );
}
