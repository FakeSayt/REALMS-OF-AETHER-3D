import { readFileSync } from "node:fs";
import vm from "node:vm";

const sourcePath = "admin-web/index.html";
const hostedPath = "backend/Realms.Api/wwwroot/admin/index.html";
const source = readFileSync(sourcePath, "utf8");
const hosted = readFileSync(hostedPath, "utf8");

if (source !== hosted) {
  throw new Error("The source admin UI and API-hosted admin UI are out of sync.");
}

const requiredIds = [
  "maintenancePanel",
  "maintenanceEnabled",
  "troopAllocationAdminPanel",
  "rewardBundleAdminPanel",
  "allocationTarget",
  "troopInventoryList",
  "rewardBundleList",
  "grantRewardBundle"
];
for (const id of requiredIds) {
  if (!source.includes('id="' + id + '"')) {
    throw new Error("Required admin UI control is missing: " + id);
  }
}

const scripts = [...source.matchAll(/<script\b[^>]*>([\s\S]*?)<\/script>/gi)];
if (scripts.length === 0) throw new Error("No inline admin UI script was found.");
for (let index = 0; index < scripts.length; index += 1) {
  new vm.Script(scripts[index][1], { filename: sourcePath + ":script-" + (index + 1) });
}

process.stdout.write("Validated " + scripts.length + " inline admin script(s), required controls and hosted UI sync.\n");
