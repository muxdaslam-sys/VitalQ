import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { of } from 'rxjs';
import { ErrorPageComponent } from './error-page.component';
import { AuthService } from '../../../core/services/auth.service';

describe('ErrorPageComponent', () => {
  const createComponentWith = async (
    routeData: Record<string, unknown>,
    authenticated: boolean,
    role: string | null
  ): Promise<{ component: ErrorPageComponent; fixture: ComponentFixture<ErrorPageComponent> }> => {
    const mockAuth = {
      isAuthenticated: signal(authenticated),
      userRole: signal(role),
      getRoleDefaultRoute: (r: string) => (r === 'Doctor' ? '/doctor' : '/login')
    };

    await TestBed.configureTestingModule({
      imports: [ErrorPageComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        {
          provide: ActivatedRoute,
          useValue: {
            data: of(routeData),
            snapshot: { data: routeData }
          }
        }
      ]
    }).compileComponents();

    const fixture = TestBed.createComponent(ErrorPageComponent);
    fixture.detectChanges();
    return { component: fixture.componentInstance, fixture };
  };

  it('should render 404 defaults and route unauthenticated users to login', async () => {
    const { component } = await createComponentWith(
      { statusCode: '404', title: 'Page Not Found', showTrackLink: true },
      false,
      null
    );

    expect(component.statusCode()).toBe('404');
    expect(component.isForbidden()).toBeFalse();
    expect(component.showTrackLink()).toBeTrue();
    expect(component.homeRoute()).toBe('/login');
    expect(component.homeLabel()).toBe('Go to Sign In');
  });

  it('should render 403 access denied and route authenticated users to their portal', async () => {
    const { component } = await createComponentWith(
      { statusCode: '403', title: 'Access Denied', showTrackLink: false },
      true,
      'Doctor'
    );

    expect(component.statusCode()).toBe('403');
    expect(component.isForbidden()).toBeTrue();
    expect(component.showTrackLink()).toBeFalse();
    expect(component.homeRoute()).toBe('/doctor');
    expect(component.homeLabel()).toBe('Return to My Portal');
  });
});
