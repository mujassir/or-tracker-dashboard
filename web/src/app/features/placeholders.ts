import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Viewing } from '../core/viewing';

const ISSUES = 'https://github.com/mujassir/or-tracker-dashboard/issues';

/** A page still to be built: says what it will show and links to its issue. */
@Component({
  selector: 'v-coming',
  imports: [RouterLink],
  template: `
    <h1>{{ title() }}</h1>
    <div class="card box">
      @if (viewing.doctor(); as d) {
        <p>For <strong>{{ d.name }}</strong> (HIS doctor ID {{ d.doctorId }}).</p>
      } @else {
        <p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p>
      }
      <p class="muted">{{ text() }}</p>
      <p class="faint">Not built yet: see <a [href]="issueUrl()" target="_blank" rel="noopener">issue #{{ issue() }}</a>.</p>
    </div>
  `,
  styles: `h1 { margin: 0 0 16px; } .box { display: grid; gap: 10px; max-width: 720px; } p { margin: 0; }`,
})
export class ComingSoon {
  viewing = inject(Viewing);
  title = input.required<string>();
  text = input.required<string>();
  issue = input.required<number>();
  issueUrl = () => `${ISSUES}/${this.issue()}`;
}

@Component({
  selector: 'v-patients',
  imports: [ComingSoon],
  template: `<v-coming title="Patients" [issue]="3"
    text="The doctor's surgical patients, each with a stage strip from admission request to post-op labs and the time since the last step." />`,
})
export class PatientsPage {}

@Component({
  selector: 'v-journey',
  imports: [ComingSoon],
  template: `<v-coming title="Journey" [issue]="4"
    text="One patient's full timeline, every step with when, who and what, and a pre-op against post-op comparison." />`,
})
export class JourneyPage {}
