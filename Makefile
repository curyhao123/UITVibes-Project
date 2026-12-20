.DEFAULT_GOAL := help
SHELL := /bin/bash

FRONTEND := frontend
BACKEND := Backend
APPHOST := UITVibes-Microservices.AppHost
SEED_SQL := $(BACKEND)/DbSeeder/rag
MOD_DATASET := $(BACKEND)/DbSeeder/moderation/eval-dataset.json
EVAL_OUT ?= .eval
GATEWAY ?= http://localhost:5512
IOS_DEVICE ?= iPhone 11
ADMIN_EMAIL ?= admin@uitvibes.com
ADMIN_PASSWORD ?= 123456
# Aspire names its Postgres container "postgres-<suffix>"; override if yours differs.
PG_CONTAINER ?= $(shell docker ps --filter name=postgres --format '{{.Names}}' | head -1)
# Aspire gives SearchService a random port each run.
SEARCH_URL ?= $(shell ss -ltnp 2>/dev/null | awk '/"SearchService"/ && /127\.0\.0\.1/ {print "http://" $$4; exit}')
# Aspire Postgres asks for a password even on the local socket, so reuse the container's own env.
tei_url = $(shell c=$$(docker ps --filter name=$(1) --format '{{.Names}}' | head -1); test -n "$$c" && docker port $$c 80 | head -1 | sed 's|^|http://|')
TEI_EMBED_URL ?= $(call tei_url,tei-embed)
TEI_RERANK_URL ?= $(call tei_url,tei-rerank)
psql = docker exec -i $(PG_CONTAINER) sh -c 'PGPASSWORD="$$POSTGRES_PASSWORD" psql -U "$${POSTGRES_USER:-postgres}" -d $(1) -v ON_ERROR_STOP=1 -q'

.PHONY: help install fe-install be-restore dev infra-up infra-down fe-start fe-android fe-ios fe-web \
	fe-start-prod fe-ios-release lint typecheck fe-build format format-check build test ci migration \
	seed-images seed-gen seed-load seed-reindex seed-status seed-eval seed-cleanup seed \
	eval-moderation eval-search eval-ask

help: ## List available targets
	@grep -hE '^[a-zA-Z_-]+:.*?## ' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*?## "} {printf "  \033[36m%-14s\033[0m %s\n", $$1, $$2}'

## ── Setup ──
install: fe-install be-restore ## Install frontend deps and restore backend packages

fe-install: ## npm ci in frontend
	cd $(FRONTEND) && npm ci

be-restore: ## dotnet restore
	cd $(BACKEND) && dotnet restore

## ── Run ──
dev: ## Run the whole backend with Aspire AppHost
	cd $(BACKEND) && dotnet run --project $(APPHOST)

infra-up: ## Start Postgres/Redis/RabbitMQ only (docker-compose)
	cd $(BACKEND) && docker compose up -d

infra-down: ## Stop docker-compose infra
	cd $(BACKEND) && docker compose down

fe-start: ## Expo dev server
	cd $(FRONTEND) && npm start

fe-android: ## Run app on Android
	cd $(FRONTEND) && npm run android

fe-ios: ## Run app on iOS
	cd $(FRONTEND) && npm run ios

fe-web: ## Run app on web
	cd $(FRONTEND) && npm run web

fe-start-prod: ## Expo dev server with production JS (no dev checks, minified)
	cd $(FRONTEND) && npx expo start --no-dev --minify

fe-ios-release: ## Release build on iOS simulator (incremental): make fe-ios-release IOS_DEVICE="iPhone 15"
	cd $(FRONTEND) && npx expo run:ios --configuration Release --device "$(IOS_DEVICE)"

## ── Checks (same as CI) ──
lint: ## Frontend lint
	cd $(FRONTEND) && npm run lint

typecheck: ## Frontend tsc --noEmit
	cd $(FRONTEND) && npx tsc --noEmit

fe-build: ## Frontend build (if a build script exists)
	cd $(FRONTEND) && npm run build --if-present

format: ## dotnet format (auto-fix)
	cd $(BACKEND) && dotnet format

format-check: ## dotnet format --verify-no-changes
	cd $(BACKEND) && dotnet format --verify-no-changes --verbosity normal

build: ## Backend Release build
	cd $(BACKEND) && dotnet build --configuration Release

test: ## Backend tests
	cd $(BACKEND) && dotnet test

ci: lint typecheck fe-build format-check build test ## Run every CI check locally

## ── Database ──
migration: ## Add EF migration: make migration SERVICE=PostService NAME=AddFoo
	@test -n "$(SERVICE)" -a -n "$(NAME)" || { echo "usage: make migration SERVICE=<Service> NAME=<Name>"; exit 1; }
	cd $(BACKEND) && dotnet ef migrations add $(NAME) --project $(SERVICE)

## ── RAG seed data (see scripts/seed/README.md) ──
seed-images: ## Upload scripts/seed/images to Cloudinary (needs CLOUDINARY_* env vars)
	python3 scripts/seed/upload_images.py scripts/seed/images

seed-gen: ## Generate seed SQL + eval-labeled.json
	python3 scripts/seed/generate.py

seed-load: ## Load seed SQL into the running Aspire Postgres
	@test -n "$(PG_CONTAINER)" || { echo "Postgres container not found, start AppHost or set PG_CONTAINER"; exit 1; }
	$(call psql,authdb) < $(SEED_SQL)/01_auth_seed.sql
	$(call psql,userdb) < $(SEED_SQL)/02_user_seed.sql
	$(call psql,postdb) < $(SEED_SQL)/03_post_seed.sql

define admin_token
$$(curl -sf -X POST $(GATEWAY)/auth/auth/login -H 'Content-Type: application/json' \
	-d '{"email":"$(ADMIN_EMAIL)","password":"$(ADMIN_PASSWORD)"}' | jq -r .accessToken)
endef

seed-reindex: ## Trigger SearchService reindex (admin login via gateway)
	curl -sf -X POST $(GATEWAY)/search/admin/reindex -H "Authorization: Bearer $(admin_token)"; echo

seed-status: ## Show reindex progress
	curl -sf $(GATEWAY)/search/admin/reindex -H "Authorization: Bearer $(admin_token)" | jq

seed-eval: ## Run labeled RAG eval (direct to SearchService: the gateway times out after 100s)
	@test -n "$(SEARCH_URL)" || { echo "SearchService port not found, set SEARCH_URL=http://127.0.0.1:<port>"; exit 1; }
	curl -sf --max-time 900 -X POST $(SEARCH_URL)/api/search/admin/evaluate -H "Authorization: Bearer $(admin_token)" \
		-H 'Content-Type: application/json' -d @$(SEED_SQL)/eval-labeled.json | jq

seed-cleanup: ## Remove all seed data, then reindex
	@test -n "$(PG_CONTAINER)" || { echo "Postgres container not found, start AppHost or set PG_CONTAINER"; exit 1; }
	$(call psql,postdb) < $(SEED_SQL)/cleanup_post.sql
	$(call psql,userdb) < $(SEED_SQL)/cleanup_user.sql
	$(call psql,authdb) < $(SEED_SQL)/cleanup_auth.sql
	$(MAKE) seed-reindex

seed: seed-gen seed-load seed-reindex ## Generate, load and reindex in one go

## ── AI evaluation (chapter 5 of the report) ──
eval-moderation: ## Moderation P/R/F1 on DbSeeder/moderation (uses the AppHost deepseek-apikey user-secret)
	@mkdir -p $(EVAL_OUT)
	@export DeepSeek__ApiKey="$$(dotnet user-secrets list --project $(BACKEND)/$(APPHOST) | sed -n 's/^Parameters:deepseek-apikey = //p')"; \
	test -n "$$DeepSeek__ApiKey" || { echo "Set Parameters:deepseek-apikey in the AppHost user-secrets"; exit 1; }; \
	dotnet run --project $(BACKEND)/Tools/ModerationEval -- $(MOD_DATASET) $(EVAL_OUT)/moderation-results.json $(BACKEND)/PostService/appsettings.json
	python3 scripts/eval/moderation_metrics.py $(EVAL_OUT)/moderation-results.json $(MOD_DATASET)

eval-search: ## Compare keyword / vector / hybrid / hybrid+rerank on eval-labeled.json (AppHost must be running)
	@test -n "$(PG_CONTAINER)" -a -n "$(TEI_EMBED_URL)" -a -n "$(TEI_RERANK_URL)" || { echo "Postgres or TEI containers not found, start AppHost first"; exit 1; }
	@mkdir -p $(EVAL_OUT)
	@dotnet run --project $(BACKEND)/Tools/SearchEval -- $(SEED_SQL)/eval-labeled.json $(EVAL_OUT)/search-results.json \
		"Host=127.0.0.1;Port=$$(docker port $(PG_CONTAINER) 5432 | head -1 | cut -d: -f2);Database=searchdb;Username=postgres;Password=$$(docker exec $(PG_CONTAINER) printenv POSTGRES_PASSWORD)" \
		$(TEI_EMBED_URL) $(TEI_RERANK_URL) $(BACKEND)/SearchService/appsettings.json
	@jq -r 'to_entries[] | .value.Report as $$r | [.key, $$r.RecallAt5, $$r.RecallAt10, $$r.Mrr, $$r.MissCount, $$r.P50LatencyMs, $$r.P95LatencyMs] | @tsv' $(EVAL_OUT)/search-results.json \
		| awk 'BEGIN {print "config\tR@5\tR@10\tMRR\tmiss\tp50\tp95"} {printf "%s\t%.3f\t%.3f\t%.3f\t%d\t%d\t%d\n", $$1, $$2, $$3, $$4, $$5, $$6, $$7}'

eval-ask: ## Citation and numeric-faithfulness check of /search/ask on 30 labeled questions
	@test -n "$(SEARCH_URL)" || { echo "SearchService port not found, set SEARCH_URL=http://127.0.0.1:<port>"; exit 1; }
	@mkdir -p $(EVAL_OUT)
	python3 scripts/eval/ask_eval.py $(SEED_SQL)/eval-labeled.json $(SEARCH_URL)/api/search/ask $(EVAL_OUT)/ask-results.json
