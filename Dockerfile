# W1 B1/B2: reproducible container build for the Retail Management Solution.
# Targets:
#   runtime   - API + built React frontend (default)
#   migrator  - self-contained EF Core migrations bundle, run as a separate controlled job
# No secrets are baked into any layer: configuration comes from the environment at run time.

# ---- Frontend build ---------------------------------------------------------
FROM node:24-bookworm-slim AS frontend
WORKDIR /src/frontend/boutiquepos-web
COPY frontend/boutiquepos-web/package.json frontend/boutiquepos-web/package-lock.json ./
# Inherited G-17: the lockfile needs --legacy-peer-deps.
RUN npm ci --legacy-peer-deps
COPY frontend/boutiquepos-web/ ./
# Same-origin API: the browser calls /api on the host that served the page.
ENV VITE_API_URL=/api
RUN npm run build

# ---- Backend build ----------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
# W7-0 (W7-03, G-03): the commit this image is built from (no .git in the build context). CI passes the exact SHA.
ARG SOURCE_REVISION=unknown
WORKDIR /src/backend
COPY backend/BoutiquePOS.sln backend/dotnet-tools.json ./
COPY backend/BoutiquePOS.Domain/BoutiquePOS.Domain.csproj BoutiquePOS.Domain/
COPY backend/BoutiquePOS.Application/BoutiquePOS.Application.csproj BoutiquePOS.Application/
COPY backend/BoutiquePOS.Infrastructure/BoutiquePOS.Infrastructure.csproj BoutiquePOS.Infrastructure/
COPY backend/BoutiquePOS.API/BoutiquePOS.API.csproj BoutiquePOS.API/
RUN dotnet restore BoutiquePOS.API/BoutiquePOS.API.csproj
COPY backend/ ./
RUN dotnet publish BoutiquePOS.API/BoutiquePOS.API.csproj -c Release -o /app/publish --no-restore -p:SourceRevisionId=$SOURCE_REVISION

# ---- Migrations bundle ------------------------------------------------------
FROM build AS bundle
RUN dotnet tool restore
# Design-time host start needs a valid signing secret (A1). A throwaway value exists only
# inside this RUN step; it is not stored in any image layer or environment.
RUN Jwt__Secret="$(head -c 48 /dev/urandom | base64)" \
    dotnet ef migrations bundle \
      --project BoutiquePOS.Infrastructure \
      --startup-project BoutiquePOS.API \
      --configuration Release \
      --self-contained -r linux-x64 \
      --output /out/efbundle

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrator
WORKDIR /migrator
COPY --from=bundle /out/efbundle ./efbundle
COPY --from=build /app/publish/appsettings.json ./appsettings.json
USER $APP_UID
# Usage: docker run --rm -e ConnectionStrings__DefaultConnection=... -e Jwt__Secret=... <image>
# EF Core takes a migration lock, so concurrent runs cannot overlap.
ENTRYPOINT ["./efbundle"]

# ---- Runtime ----------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG SOURCE_REVISION=unknown
LABEL org.opencontainers.image.revision=$SOURCE_REVISION
# W3 slice 7: OCR program for scanned supplier bills (Tesseract, Apache-2.0), run by the API as a
# separate process with a time limit. English language data only. No network use.
RUN apt-get update \
 && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-eng \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish ./
# Program.cs serves the SPA from <ContentRoot>/../../frontend/boutiquepos-web/dist
COPY --from=frontend /src/frontend/boutiquepos-web/dist /frontend/boutiquepos-web/dist
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:5210 \
    Logging__Console__FormatterName=json \
    Logging__Console__FormatterOptions__IncludeScopes=true
EXPOSE 5210
USER $APP_UID
ENTRYPOINT ["dotnet", "BoutiquePOS.API.dll"]