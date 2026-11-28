$execute store result storage apace_challenge_events:stat n int 1 run scoreboard players get @s ap_k_$(mob)
$data modify storage apace_challenge_events:stat stat set value "kill_$(mob)"
$scoreboard players set @s ap_k_$(mob) 0
function apace_challenge_events:stat/emit with storage apace_challenge_events:stat
