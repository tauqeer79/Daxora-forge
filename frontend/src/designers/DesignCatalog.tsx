import { Pipelines, NewPipeline } from "./PipelineCatalog";
import { Models, NewModel } from "./ModelCatalog";
import { Profiles, ProfileDetail } from "./ProfileCatalog";
import { StepsCatalog, Relationships } from "./StepCatalog";
export const designCatalogRoutes = [
  "/pipelines",
  "/pipelines/new",
  "/models",
  "/models/new",
  "/profiling",
  "/profiling/:id",
  "/transformations",
  "/aggregations",
  "/relationships",
];
export function DesignCatalogScreen({ path }: { path: string }) {
  switch (path) {
    case "/pipelines":
      return <Pipelines />;
    case "/pipelines/new":
      return <NewPipeline />;
    case "/models":
      return <Models />;
    case "/models/new":
      return <NewModel />;
    case "/profiling":
      return <Profiles />;
    case "/transformations":
      return <StepsCatalog aggregates={false} />;
    case "/aggregations":
      return <StepsCatalog aggregates />;
    case "/relationships":
      return <Relationships />;
    default:
      return <ProfileDetail id={path.split("/")[2]} />;
  }
}
