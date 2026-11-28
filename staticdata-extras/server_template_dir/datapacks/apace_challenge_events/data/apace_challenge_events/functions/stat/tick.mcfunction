scoreboard players add #tick ap_st_clock 1
execute if score #tick ap_st_clock matches 100.. run function apace_challenge_events:stat/flush
