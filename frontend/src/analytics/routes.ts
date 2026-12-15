export function matchAnalytics(path: string) {
  return (
    path === "/predictions" ||
    path === "/experiments" ||
    path === "/feature-store" ||
    path === "/ask" ||
    path === "/data-iq" ||
    path === "/charts" ||
    path === "/charts/edit" ||
    /^\/dashboards\/[a-f0-9-]{36}$/i.test(path)
  );
}
