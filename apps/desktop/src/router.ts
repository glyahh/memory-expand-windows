import { createRouter, createWebHashHistory } from 'vue-router';
import ExpandView from './views/ExpandView.vue';
import HelpView from './views/HelpView.vue';
import HistoryView from './views/HistoryView.vue';
import MonitorView from './views/MonitorView.vue';

export const router = createRouter({
  history: createWebHashHistory(),
  routes: [
    { path: '/', redirect: '/expand' },
    { path: '/expand', component: ExpandView },
    { path: '/monitor', component: MonitorView },
    { path: '/history', component: HistoryView },
    { path: '/help', component: HelpView }
  ],
  scrollBehavior: () => ({ top: 0 })
});
