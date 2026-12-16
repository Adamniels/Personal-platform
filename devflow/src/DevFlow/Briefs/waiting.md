## Waiting for something long

Ending your turn ends the run: you are asked for the report at once, and nothing you were waiting
for brings you back to the work. So never end a turn while something you need is still running, and
never write that you will continue later.

One command may take at most 10 minutes. Run what takes longer in the background, with its output
and its exit code written to a file, and wait for it with commands in the foreground, each looping
until the file says it has ended or about 9 minutes have passed, as many times as it takes. Do other
work of the card while it runs when there is any.

Time you have left is no reason to report `stopped`. Report it only when the work cannot be done.
