import { Discovery, Catalog, CatalogItem } from "./DataCatalog";
import { Preparation } from "./Preparation";
import { FlowScreen } from "./FlowScreen";
import { StepGroups, RunForms, CodeLibrary } from "./ReusableDesigns";
import { Pipelines, NewPipeline } from "./PipelineCatalog";
import { Models, NewModel } from "./ModelCatalog";
import { Profiles, ProfileDetail } from "./ProfileCatalog";
import { StepsCatalog, Relationships } from "./StepCatalog";
export const designCatalogRoutes = [
  "/discovery",
  "/catalog",
  "/catalog/item",
  "/prepare/:id",
  "/flow",
  "/step-groups",
  "/run-forms",
  "/library",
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
  if (path.startsWith("/prepare/"))
    return <Preparation id={path.split("/")[2]} />;
  switch (path) {
    case "/discovery":
      return <Discovery />;
    case "/catalog":
      return <Catalog />;
    case "/catalog/item":
      return <CatalogItem />;
    case "/flow":
      return <FlowScreen />;
    case "/step-groups":
      return <StepGroups />;
    case "/run-forms":
      return <RunForms />;
    case "/library":
      return <CodeLibrary />;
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
