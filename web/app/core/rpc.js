export async function request(command, parameters = {}) {
  const response = await fetch("/rpc", {
    method: "POST", headers: {"Content-Type": "application/json"},
    body: JSON.stringify({id: crypto.randomUUID(), type: "command", command, parameters})
  });
  const reply = await response.json();
  if (!response.ok || reply.status !== "ok") throw Error(reply.error?.code || "HTTP " + response.status);
  $("#connection").addClass("live").text("Порт " + location.port);
  if (reply.result.errors?.length) throw Error(reply.result.errors.join(" · "));
  return reply.result;
}

export const pending = new Map();
